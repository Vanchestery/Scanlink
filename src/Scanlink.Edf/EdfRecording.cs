using System.Globalization;

namespace Scanlink.Edf;

/// <summary>
/// Открытая запись EDF или BDF. Заголовок читается сразу, отсчёты — только то окно, которое попросили.
/// Поток должен уметь перематывать позицию: файл на диске подходит, разовый сетевой поток без перемотки — нет.
/// </summary>
public sealed class EdfRecording : IDisposable
{
    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private readonly object _gate = new();
    private readonly long _headerBytes;
    private readonly long _recordSize;
    private readonly int _bytesPerSample;
    private readonly long[] _signalOffset;
    private readonly int[] _annotationSignals;
    private double[]? _onsets;
    private bool _disposed;

    private EdfRecording(
        Stream stream,
        bool ownsStream,
        long headerBytes,
        long recordSize,
        int bytesPerSample,
        long[] signalOffset,
        int[] annotationSignals,
        EdfFileKind kind,
        string patient,
        string recordingId,
        DateTime start,
        string reserved,
        int dataRecordCount,
        double recordDurationSeconds,
        IReadOnlyList<EdfSignal> signals)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        _headerBytes = headerBytes;
        _recordSize = recordSize;
        _bytesPerSample = bytesPerSample;
        _signalOffset = signalOffset;
        _annotationSignals = annotationSignals;
        Kind = kind;
        Patient = patient;
        RecordingId = recordingId;
        Start = start;
        Reserved = reserved;
        DataRecordCount = dataRecordCount;
        RecordDurationSeconds = recordDurationSeconds;
        Signals = signals;
    }

    public EdfFileKind Kind { get; }

    /// <summary>Поле пациента из заголовка. В клиническом файле здесь бывает ФИО, в журнал и в git его не писать.</summary>
    public string Patient { get; }

    public string RecordingId { get; }

    /// <summary>Местное время начала из заголовка, без часового пояса.</summary>
    public DateTime Start { get; }

    public string Reserved { get; }

    public int DataRecordCount { get; }

    public double RecordDurationSeconds { get; }

    public IReadOnlyList<EdfSignal> Signals { get; }

    /// <summary>2 для EDF, 3 для BDF.</summary>
    public int BytesPerSample => _bytesPerSample;

    /// <summary>
    /// Длина записи в секундах по шкале времени файла.
    /// У прерывистого файла это больше, чем число блоков умножить на длину блока: дырки входят в срок.
    /// </summary>
    public double RecordedSpanSeconds
    {
        get
        {
            if (DataRecordCount == 0)
                return 0;

            if (RecordDurationSeconds == 0)
            {
                var annotations = ReadAnnotations();
                if (annotations.Count == 0)
                    return 0;
                return annotations.Max(item => item.OnsetSeconds + (item.DurationSeconds ?? 0));
            }

            var onsets = Onsets();
            return onsets[^1] + RecordDurationSeconds;
        }
    }

    public static EdfRecording Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            return Open(stream, ownsStream: true);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static EdfRecording Open(Stream stream) => Open(stream, ownsStream: false);

    public bool HasAnnotations => _annotationSignals.Length > 0;

    public long AnnotationOrigin => _headerBytes;

    public long AnnotationStride => _recordSize;

    /// <summary>
    /// Метки из уже прочитанного куска файла. Каналы кривых не разбираются.
    /// Кусок должен начинаться на границе блока, иначе блок на стыке пропускается.
    /// </summary>
    public void CollectAnnotations(long sliceStart, ReadOnlySpan<byte> slice, ICollection<EdfAnnotation> into)
    {
        if (_annotationSignals.Length == 0 || _recordSize <= 0 || slice.Length == 0 || DataRecordCount <= 0)
            return;

        var dataStart = _headerBytes;
        var dataEnd = dataStart + (long)DataRecordCount * _recordSize;
        var from = Math.Max(sliceStart, dataStart);
        var to = Math.Min(sliceStart + slice.Length, dataEnd);
        if (to <= from)
            return;

        var first = (int)((from - dataStart) / _recordSize);
        var last = (int)((to - 1 - dataStart) / _recordSize);
        for (var record = first; record <= last && record < DataRecordCount; record++)
        {
            foreach (var signal in _annotationSignals)
            {
                var length = checked((int)((long)Signals[signal].SamplesPerRecord * _bytesPerSample));
                if (length <= 0)
                    continue;
                var position = dataStart + (long)record * _recordSize + _signalOffset[signal];
                var local = position - sliceStart;
                if (local < 0 || local + length > slice.Length)
                    continue;
                foreach (var tal in TalParser.Parse(slice.Slice((int)local, length)))
                {
                    if (tal.Text.Length == 0)
                        continue;
                    into.Add(new EdfAnnotation(tal.OnsetSeconds, tal.DurationSeconds, tal.Text));
                }
            }
        }
    }

    public IReadOnlyList<EdfAnnotation> ReadAnnotations()
    {
        ThrowIfDisposed();
        if (_annotationSignals.Length == 0)
            return [];

        var result = new List<EdfAnnotation>();
        for (var record = 0; record < DataRecordCount; record++)
        {
            foreach (var signal in _annotationSignals)
            {
                foreach (var tal in ReadTals(record, signal))
                {
                    if (tal.Text.Length == 0)
                        continue;
                    result.Add(new EdfAnnotation(tal.OnsetSeconds, tal.DurationSeconds, tal.Text));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Окно одного сигнала в физических единицах, начиная с <paramref name="startSeconds"/> и длиной <paramref name="seconds"/>.
    /// </summary>
    public PhysicalWindow ReadPhysical(int signalIndex, double startSeconds, double seconds)
    {
        ThrowIfDisposed();
        if (signalIndex < 0 || signalIndex >= Signals.Count)
            throw new ArgumentOutOfRangeException(nameof(signalIndex));
        if (startSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(startSeconds));
        if (seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));

        var signal = Signals[signalIndex];
        if (signal.IsAnnotation)
            throw new InvalidOperationException($"Сигнал «{signal.Label}» хранит аннотации, а не кривую.");
        if (signal.SampleRateHz is not double rate || rate <= 0)
            throw new InvalidOperationException("У этой записи нет шкалы времени: длина блока в заголовке равна нулю.");

        var startIndex = ToSampleIndex(startSeconds, rate);
        var endIndex = ToSampleIndex(startSeconds + seconds, rate);
        if (endIndex < startIndex)
            throw new ArgumentOutOfRangeException(nameof(seconds));

        var count = checked((int)(endIndex - startIndex));
        var samples = new double[count];
        if (count == 0 || DataRecordCount == 0 || RecordDurationSeconds <= 0)
        {
            Array.Fill(samples, double.NaN);
            return new PhysicalWindow(startSeconds, rate, samples);
        }

        Array.Fill(samples, double.NaN);
        var windowEnd = startSeconds + seconds;
        var continuous = Kind is not EdfFileKind.EdfPlusD and not EdfFileKind.BdfPlusD;
        int firstRecord;
        int lastRecord;
        double[]? onsets = null;
        if (continuous)
        {
            firstRecord = (int)Math.Floor(startSeconds / RecordDurationSeconds);
            if (firstRecord < 0)
                firstRecord = 0;
            if (firstRecord >= DataRecordCount)
                firstRecord = DataRecordCount - 1;
            lastRecord = (int)Math.Floor((windowEnd - 1e-9) / RecordDurationSeconds);
            if (lastRecord < firstRecord)
                lastRecord = firstRecord;
            if (lastRecord >= DataRecordCount)
                lastRecord = DataRecordCount - 1;
        }
        else
        {
            onsets = Onsets();
            firstRecord = 0;
            lastRecord = onsets.Length - 1;
        }

        for (var record = firstRecord; record <= lastRecord; record++)
        {
            var recordStart = continuous ? record * RecordDurationSeconds : onsets![record];
            var recordEnd = recordStart + RecordDurationSeconds;
            if (recordEnd <= startSeconds || recordStart >= windowEnd)
                continue;

            var digital = ReadDigital(record, signal);
            var recordIndex = ToSampleIndex(recordStart, rate);
            for (var i = 0; i < digital.Length; i++)
            {
                var output = recordIndex + i - startIndex;
                if ((ulong)output < (ulong)samples.Length)
                    samples[output] = ToPhysical(digital[i], signal);
            }
        }

        return new PhysicalWindow(startSeconds, rate, samples);
    }

    /// <summary>
    /// Подставляет уже собранную таблицу «блок → время». Дальше окно не перечитывает аннотации.
    /// </summary>
    public void InstallOnsets(ReadOnlySpan<double> onsets)
    {
        if (onsets.Length != DataRecordCount)
            throw new ArgumentException("Число времён блоков не совпадает с записью.", nameof(onsets));
        _onsets = onsets.ToArray();
    }

    public double[] CopyOnsets() => (double[])Onsets().Clone();

    /// <summary>
    /// Время начала блока из уже прочитанного куска. Берётся первая метка аннотации, без текста пробы.
    /// </summary>
    public void CollectOnsets(long sliceStart, ReadOnlySpan<byte> slice, double[] onsets)
    {
        if (_annotationSignals.Length == 0 || _recordSize <= 0 || slice.Length == 0 || onsets.Length < DataRecordCount)
            return;

        var signal = _annotationSignals[0];
        var length = checked((int)((long)Signals[signal].SamplesPerRecord * _bytesPerSample));
        if (length <= 0)
            return;

        var dataStart = _headerBytes;
        var dataEnd = dataStart + (long)DataRecordCount * _recordSize;
        var from = Math.Max(sliceStart, dataStart);
        var to = Math.Min(sliceStart + slice.Length, dataEnd);
        if (to <= from)
            return;

        var first = (int)((from - dataStart) / _recordSize);
        var last = (int)((to - 1 - dataStart) / _recordSize);
        for (var record = first; record <= last && record < DataRecordCount; record++)
        {
            var position = dataStart + (long)record * _recordSize + _signalOffset[signal];
            var local = position - sliceStart;
            if (local < 0 || local + length > slice.Length)
                continue;
            var tals = TalParser.Parse(slice.Slice((int)local, length));
            if (tals.Count > 0)
                onsets[record] = tals[0].OnsetSeconds;
        }
    }

    /// <summary>Секунды, где после блока начинается дырка. Черта на шкале ставится сюда.</summary>
    public IReadOnlyList<double> Breaks()
    {
        var onsets = Onsets();
        var duration = RecordDurationSeconds;
        var list = new List<double>();
        if (onsets.Length == 0 || duration <= 0)
            return list;
        if (onsets[0] > 0.001)
            list.Add(0);
        for (var i = 0; i < onsets.Length - 1; i++)
        {
            var end = onsets[i] + duration;
            if (onsets[i + 1] > end + 0.001)
                list.Add(end);
        }

        return list;
    }

    /// <summary>Блоки, чьё время пересекает окно. У сплошной записи это номер по часам, у прерывистой — по таблице.</summary>
    public (int First, int Last) RecordsOverlapping(double startSeconds, double seconds)
    {
        if (DataRecordCount <= 0 || RecordDurationSeconds <= 0)
            return (0, -1);

        var end = startSeconds + Math.Max(0, seconds);
        if (Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
            return DiscontinuousRecords(startSeconds, end);

        var first = (int)Math.Floor(Math.Max(0, startSeconds) / RecordDurationSeconds);
        if (first >= DataRecordCount)
            first = DataRecordCount - 1;
        if (first < 0)
            first = 0;
        var last = (int)Math.Floor((end - 1e-9) / RecordDurationSeconds);
        if (last < first)
            last = first;
        if (last >= DataRecordCount)
            last = DataRecordCount - 1;
        return (first, last);
    }

    /// <summary>
    /// Сколько байт от начала файла нужно, чтобы прочитать окно сплошной записи.
    /// </summary>
    public long BytesNeeded(double startSeconds, double seconds)
    {
        var continuous = Kind is not EdfFileKind.EdfPlusD and not EdfFileKind.BdfPlusD;
        if (!continuous || _recordSize <= 0 || RecordDurationSeconds <= 0 || DataRecordCount == 0)
            return _stream.Length;

        var end = startSeconds + Math.Max(0, seconds);
        if (end <= 0)
            return _headerBytes;

        var last = (int)Math.Floor((end - 1e-6) / RecordDurationSeconds);
        if (last < 0)
            last = 0;
        if (last >= DataRecordCount)
            last = DataRecordCount - 1;

        var offset = _headerBytes + (long)(last + 1) * _recordSize;
        return offset > _stream.Length ? _stream.Length : offset;
    }

    /// <summary>
    /// Байты, без которых это окно не прочитать. У сплошной записи это блоки окна.
    /// У прерывистой — только блоки, чьё время попадает в окно, по таблице аннотаций.
    /// </summary>
    public (long From, long To) ByteWindow(double startSeconds, double seconds)
    {
        if (Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
            return DiscontinuousBytes(startSeconds, seconds);

        var to = BytesNeeded(startSeconds, seconds);
        if (_recordSize <= 0 || RecordDurationSeconds <= 0 || DataRecordCount == 0)
            return (0, to);

        var (first, _) = RecordsOverlapping(startSeconds, seconds);
        var from = _headerBytes + (long)first * _recordSize;
        if (from > to)
            from = to;
        return (from, to);
    }

    private (long From, long To) DiscontinuousBytes(double startSeconds, double seconds)
    {
        if (_recordSize <= 0 || RecordDurationSeconds <= 0 || DataRecordCount == 0)
            return (0, _stream.Length);

        var (first, last) = RecordsOverlapping(startSeconds, seconds);
        if (last < first)
            return (_headerBytes, _headerBytes);

        var from = _headerBytes + (long)first * _recordSize;
        var to = _headerBytes + (long)(last + 1) * _recordSize;
        if (to > _stream.Length)
            to = _stream.Length;
        if (from > to)
            from = to;
        return (from, to);
    }

    private (int First, int Last) DiscontinuousRecords(double start, double end)
    {
        var onsets = Onsets();
        var duration = RecordDurationSeconds;
        var count = onsets.Length;
        var low = 0;
        var high = count - 1;
        var first = count;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (onsets[mid] + duration > start + 1e-9)
            {
                first = mid;
                high = mid - 1;
            }
            else
            {
                low = mid + 1;
            }
        }

        low = first;
        high = count - 1;
        var last = first - 1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (onsets[mid] < end - 1e-9)
            {
                last = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return (first, last);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_ownsStream)
            _stream.Dispose();
    }

    internal static EdfRecording Open(Stream stream, bool ownsStream)
    {
        if (!stream.CanRead)
            throw new ArgumentException("Поток нельзя читать.", nameof(stream));
        if (!stream.CanSeek)
            throw new ArgumentException("Поток должен перематываться: читатель берёт из файла только нужное окно.", nameof(stream));

        stream.Position = 0;
        Span<byte> versionBytes = stackalloc byte[8];
        stream.ReadExactly(versionBytes);
        var isBdf = versionBytes[0] == 0xFF;
        if (isBdf)
        {
            var marker = HeaderEncoding.Decode(versionBytes[1..]);
            if (!marker.Equals("BIOSEMI", StringComparison.Ordinal))
                throw new EdfFormatException("Первый байт файла равен FF, но это не BDF BioSemi.");
        }
        else if (versionBytes[0] != (byte)'0')
        {
            throw new EdfFormatException("Файл не похож на EDF: версия в заголовке не «0» и не BDF.");
        }

        var patient = ReadText(stream, 80);
        var recordingId = ReadText(stream, 80);
        var startDate = ReadAscii(stream, 8);
        var startTime = ReadAscii(stream, 8);
        var headerBytes = ParseInt(ReadAscii(stream, 8), "длина заголовка");
        var reserved = ReadAscii(stream, 44).Trim();
        var dataRecordCount = ParseInt(ReadAscii(stream, 8), "число блоков");
        var recordDuration = ParseDouble(ReadAscii(stream, 8), "длина блока");
        var signalCount = ParseInt(ReadAscii(stream, 4), "число сигналов");

        if (signalCount <= 0 || signalCount > 1024)
            throw new EdfFormatException($"Число сигналов {signalCount} не входит в диапазон 1..1024.");
        if (recordDuration < 0)
            throw new EdfFormatException("Длина блока не может быть отрицательной.");
        if (headerBytes != (signalCount + 1) * 256)
            throw new EdfFormatException($"Длина заголовка {headerBytes} не сходится с числом сигналов {signalCount}.");

        var labels = ReadTextFields(stream, signalCount, 16);
        var transducers = ReadTextFields(stream, signalCount, 80);
        var dimensions = ReadTextFields(stream, signalCount, 8);
        var physicalMin = ReadDoubleFields(stream, signalCount, "физический минимум");
        var physicalMax = ReadDoubleFields(stream, signalCount, "физический максимум");
        var digitalMin = ReadIntFields(stream, signalCount, "цифровой минимум");
        var digitalMax = ReadIntFields(stream, signalCount, "цифровой максимум");
        var prefiltering = ReadTextFields(stream, signalCount, 80);
        var samplesPerRecord = ReadIntFields(stream, signalCount, "отсчётов в блоке");
        _ = ReadRawFields(stream, signalCount, 32);

        if (stream.Position != headerBytes)
            throw new EdfFormatException("После разбора заголовка позиция в файле не совпала с заявленной длиной заголовка.");

        var bytesPerSample = isBdf ? 3 : 2;
        var kind = DetectKind(isBdf, reserved);
        var signals = new EdfSignal[signalCount];
        var annotationSignals = new List<int>();
        var signalOffset = new long[signalCount];
        long cursor = 0;
        for (var i = 0; i < signalCount; i++)
        {
            if (samplesPerRecord[i] < 0)
                throw new EdfFormatException($"У сигнала {i} отрицательное число отсчётов в блоке.");

            var isAnnotation = IsAnnotationLabel(labels[i]);
            if (isAnnotation)
                annotationSignals.Add(i);

            double? rate = null;
            if (!isAnnotation && recordDuration > 0)
                rate = samplesPerRecord[i] / recordDuration;

            signals[i] = new EdfSignal
            {
                Index = i,
                Label = labels[i],
                Transducer = transducers[i],
                Dimension = dimensions[i],
                PhysicalMin = physicalMin[i],
                PhysicalMax = physicalMax[i],
                DigitalMin = digitalMin[i],
                DigitalMax = digitalMax[i],
                Prefiltering = prefiltering[i],
                SamplesPerRecord = samplesPerRecord[i],
                SampleRateHz = rate,
                IsAnnotation = isAnnotation,
            };
            signalOffset[i] = cursor;
            cursor += (long)samplesPerRecord[i] * bytesPerSample;
        }

        if (dataRecordCount == -1)
        {
            if (cursor == 0)
                throw new EdfFormatException("Число блоков равно -1, а размер блока нулевой: длину файла не посчитать.");
            var payload = stream.Length - headerBytes;
            if (payload % cursor != 0)
                throw new EdfFormatException("Число блоков равно -1, но длина файла не делится на размер блока.");
            dataRecordCount = (int)(payload / cursor);
        }

        if (dataRecordCount < 0)
            throw new EdfFormatException($"Число блоков {dataRecordCount} некорректно.");

        var discontinuous = kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD;
        if (discontinuous && annotationSignals.Count == 0)
            throw new EdfFormatException("Прерывистый EDF+ без канала аннотаций: время блоков взять неоткуда.");

        return new EdfRecording(
            stream,
            ownsStream,
            headerBytes,
            cursor,
            bytesPerSample,
            signalOffset,
            annotationSignals.ToArray(),
            kind,
            patient,
            recordingId,
            ParseStart(startDate, startTime),
            reserved,
            dataRecordCount,
            recordDuration,
            signals);
    }

    private double[] Onsets()
    {
        if (_onsets is not null)
            return _onsets;

        lock (_gate)
        {
            if (_onsets is not null)
                return _onsets;
            _onsets = BuildOnsets();
            return _onsets;
        }
    }

    private double[] BuildOnsets()
    {
        var onsets = new double[DataRecordCount];
        var discontinuous = Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD;
        if (discontinuous)
        {
            var signal = _annotationSignals[0];
            for (var record = 0; record < onsets.Length; record++)
            {
                var tals = ReadTals(record, signal);
                if (tals.Count == 0)
                    throw new EdfFormatException($"У блока {record} нет аннотации со временем начала.");
                onsets[record] = tals[0].OnsetSeconds;
            }
        }
        else
        {
            for (var record = 0; record < onsets.Length; record++)
                onsets[record] = record * RecordDurationSeconds;
        }

        _onsets = onsets;
        return onsets;
    }

    private List<TalParser.Tal> ReadTals(int record, int signal)
    {
        var bytes = ReadSignalBytes(record, signal);
        return TalParser.Parse(bytes);
    }

    private int[] ReadDigital(int record, EdfSignal signal)
    {
        var bytes = ReadSignalBytes(record, signal.Index);
        var count = signal.SamplesPerRecord;
        var values = new int[count];
        for (var i = 0; i < count; i++)
            values[i] = ReadSample(bytes, i * _bytesPerSample);
        return values;
    }

    private byte[] ReadSignalBytes(int record, int signal)
    {
        var count = (long)Signals[signal].SamplesPerRecord * _bytesPerSample;
        if (count > int.MaxValue)
            throw new EdfFormatException("В одном блоке слишком много отсчётов.");

        var buffer = new byte[count];
        var position = _headerBytes + record * _recordSize + _signalOffset[signal];
        lock (_gate)
        {
            try
            {
                _stream.Position = position;
                _stream.ReadExactly(buffer);
            }
            catch (EndOfStreamException exception)
            {
                throw new EdfFormatException($"Блок {record} выходит за конец файла.", exception);
            }
        }

        return buffer;
    }

    private int ReadSample(byte[] bytes, int offset)
    {
        if (_bytesPerSample == 2)
            return (short)(bytes[offset] | (bytes[offset + 1] << 8));

        var value = bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16);
        if ((value & 0x800000) != 0)
            value |= unchecked((int)0xFF000000);
        return value;
    }

    private static double ToPhysical(int digital, EdfSignal signal)
    {
        var digitalSpan = signal.DigitalMax - signal.DigitalMin;
        if (digitalSpan == 0)
            return signal.PhysicalMin;

        var ratio = (digital - (double)signal.DigitalMin) / digitalSpan;
        return ratio * (signal.PhysicalMax - signal.PhysicalMin) + signal.PhysicalMin;
    }

    private static long ToSampleIndex(double timeSeconds, double sampleRateHz) =>
        (long)Math.Round(timeSeconds * sampleRateHz, MidpointRounding.AwayFromZero);

    private static EdfFileKind DetectKind(bool bdf, string reserved)
    {
        var discontinuous = reserved.StartsWith("EDF+D", StringComparison.Ordinal)
            || reserved.StartsWith("BDF+D", StringComparison.Ordinal);
        var plus = discontinuous
            || reserved.StartsWith("EDF+C", StringComparison.Ordinal)
            || reserved.StartsWith("BDF+C", StringComparison.Ordinal);

        if (bdf)
        {
            if (discontinuous)
                return EdfFileKind.BdfPlusD;
            return plus ? EdfFileKind.BdfPlusC : EdfFileKind.Bdf;
        }

        if (discontinuous)
            return EdfFileKind.EdfPlusD;
        return plus ? EdfFileKind.EdfPlusC : EdfFileKind.ClassicEdf;
    }

    private static bool IsAnnotationLabel(string label) =>
        label.Equals("EDF Annotations", StringComparison.OrdinalIgnoreCase)
        || label.Equals("BDF Annotations", StringComparison.OrdinalIgnoreCase);

    private static DateTime ParseStart(string date, string time)
    {
        var dateText = date.Trim();
        var timeText = time.Trim();
        if (dateText.Length != 8 || timeText.Length != 8
            || dateText[2] != '.' || dateText[5] != '.'
            || timeText[2] != '.' || timeText[5] != '.')
        {
            throw new EdfFormatException($"Дата «{dateText}» или время «{timeText}» не в формате dd.mm.yy hh.mm.ss.");
        }

        var day = ParseInt(dateText[..2], "день");
        var month = ParseInt(dateText[3..5], "месяц");
        var yearShort = ParseInt(dateText[6..8], "год");
        var hour = ParseInt(timeText[..2], "час");
        var minute = ParseInt(timeText[3..5], "минута");
        var second = ParseInt(timeText[6..8], "секунда");
        var year = yearShort <= 84 ? 2000 + yearShort : 1900 + yearShort;

        try
        {
            return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new EdfFormatException($"Дата {dateText} {timeText} не существует.", exception);
        }
    }

    private static string ReadText(Stream stream, int width) => HeaderEncoding.Decode(ReadRaw(stream, width));

    private static string ReadAscii(Stream stream, int width) => EncodingAscii(ReadRaw(stream, width));

    private static string EncodingAscii(byte[] bytes)
    {
        var end = bytes.Length;
        while (end > 0 && (bytes[end - 1] == (byte)' ' || bytes[end - 1] == 0))
            end--;
        return System.Text.Encoding.ASCII.GetString(bytes, 0, end);
    }

    private static string[] ReadTextFields(Stream stream, int count, int width)
    {
        var values = new string[count];
        for (var i = 0; i < count; i++)
            values[i] = ReadText(stream, width);
        return values;
    }

    private static int[] ReadIntFields(Stream stream, int count, string field)
    {
        var values = new int[count];
        for (var i = 0; i < count; i++)
            values[i] = ParseInt(ReadAscii(stream, 8), field);
        return values;
    }

    private static double[] ReadDoubleFields(Stream stream, int count, string field)
    {
        var values = new double[count];
        for (var i = 0; i < count; i++)
            values[i] = ParseDouble(ReadAscii(stream, 8), field);
        return values;
    }

    private static byte[][] ReadRawFields(Stream stream, int count, int width)
    {
        var values = new byte[count][];
        for (var i = 0; i < count; i++)
            values[i] = ReadRaw(stream, width);
        return values;
    }

    private static byte[] ReadRaw(Stream stream, int width)
    {
        var bytes = new byte[width];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static int ParseInt(string raw, string field)
    {
        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new EdfFormatException($"Поле «{field}» не целое число: «{raw.Trim()}».");
        return value;
    }

    private static double ParseDouble(string raw, string field)
    {
        var text = raw.Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new EdfFormatException($"Поле «{field}» не число: «{raw.Trim()}».");
        return value;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(EdfRecording));
    }
}
