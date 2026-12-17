namespace Scanlink.Web;

/// <summary>Один ответ сервера: кусок файла и полная длина.</summary>
public sealed record FileSlice(long Offset, byte[] Bytes, long Total);

/// <summary>
/// Файл заявки приходит кусками. Уже пришедший кусок можно читать, не дожидаясь хвоста.
/// Сначала закрывается начало. Если экран просит другое место, следующий кусок берётся там,
/// потом загрузка идёт к концу, а дыры добираются в конце.
/// </summary>
public sealed class FillingFile : IDisposable
{
    public const int SliceBytes = 1024 * 1024;

    private readonly byte[] _data;
    private readonly List<(long Start, long End)> _covered = [];
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cancel = new();
    private long _wantFrom;
    private long _wantTo;
    private bool _haveWant;
    private bool _done;
    private bool _disposed;
    private Exception? _fault;

    private FillingFile(byte[] data) => _data = data;

    public long Length => _data.LongLength;

    public bool Complete => _fault is null && Covers(0, Length);

    public bool Has(long end) => Covers(0, end);

    public bool Covers(long from, long to)
    {
        if (to <= from)
            return _fault is null;
        lock (_gate)
            return SpanCovered(from, to);
    }

    public void Want(long from, long to)
    {
        lock (_gate)
        {
            _wantFrom = Math.Clamp(from, 0, Length);
            _wantTo = Math.Clamp(to, 0, Length);
            _haveWant = _wantTo > _wantFrom;
        }
    }

    public static async Task<FillingFile?> Open(
        Func<long, long, CancellationToken, Task<FileSlice?>> fetch,
        CancellationToken cancel = default)
    {
        var first = await fetch(0, SliceBytes - 1, cancel);
        if (first is null || first.Offset != 0 || first.Total <= 0 || first.Total > int.MaxValue || first.Bytes.Length == 0)
            return null;

        var file = new FillingFile(new byte[(int)first.Total]);
        if (!file.Write(first))
        {
            file.Dispose();
            return null;
        }

        if (!file.Complete)
            _ = file.Pump(fetch, first.Offset + first.Bytes.Length);
        else
            Volatile.Write(ref file._done, true);

        return file;
    }

    public Stream OpenView() => new View(this);

    /// <summary>Сколько байт нужно, чтобы разобрать заголовок. Для неизвестной длины блоков — весь файл.</summary>
    public long HeaderNeed()
    {
        var have = Prefix();
        if (have < 256 && !Volatile.Read(ref _done))
            return Math.Min(Length, 256);

        if (_data.Length < 256)
            return Length;

        var records = ParseInt(236, 8);
        if (records < 0)
            return Length;

        var header = ParseInt(184, 8);
        if (header < 256)
            header = 256;
        return Math.Min(Length, header);
    }

    public Task WaitAsync(long end, CancellationToken cancel = default) => WaitSpanAsync(0, end, cancel);

    public async Task WaitSpanAsync(long from, long to, CancellationToken cancel = default)
    {
        if (to < from)
            to = from;
        from = Math.Clamp(from, 0, Length);
        to = Math.Clamp(to, 0, Length);
        while (!Covers(from, to) && !Volatile.Read(ref _done) && _fault is null)
        {
            cancel.ThrowIfCancellationRequested();
            await Task.Delay(20, cancel);
        }

        if (_fault is not null)
            throw new IOException("Файл оборвался до конца.", _fault);
        if (!Covers(from, to))
            throw new IOException("Файл оборвался до конца.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Volatile.Write(ref _done, true);
        _cancel.Cancel();
    }

    private async Task Pump(Func<long, long, CancellationToken, Task<FileSlice?>> fetch, long forward)
    {
        try
        {
            while (!Complete)
            {
                _cancel.Token.ThrowIfCancellationRequested();
                long from;
                lock (_gate)
                {
                    var wanted = _haveWant ? Uncovered(_wantFrom, _wantTo) : -1;
                    if (wanted >= 0)
                        from = Align(wanted);
                    else if (forward < Length && Uncovered(forward, Length) is var ahead && ahead >= 0)
                        from = Align(ahead);
                    else
                    {
                        var hole = Uncovered(0, Length);
                        if (hole < 0)
                            break;
                        from = Align(hole);
                    }
                }

                var to = Math.Min(Length - 1, from + SliceBytes - 1);
                if (Covers(from, to + 1))
                {
                    forward = Math.Max(forward, to + 1);
                    continue;
                }

                var slice = await fetch(from, to, _cancel.Token);
                if (slice is null || !Write(slice) || !Covers(from, from + 1))
                    throw new IOException("Файл оборвался до конца.");
                forward = Math.Max(forward, slice.Offset + slice.Bytes.Length);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _fault = exception;
        }
        finally
        {
            Volatile.Write(ref _done, true);
        }
    }

    private bool Write(FileSlice slice)
    {
        if (slice.Bytes.Length == 0 || slice.Offset < 0 || slice.Offset > Length)
            return false;
        var count = (int)Math.Min(slice.Bytes.Length, Length - slice.Offset);
        if (count <= 0)
            return false;

        lock (_gate)
        {
            Buffer.BlockCopy(slice.Bytes, 0, _data, (int)slice.Offset, count);
            AddCovered(slice.Offset, slice.Offset + count);
        }

        return true;
    }

    private long Prefix()
    {
        lock (_gate)
            return Contiguous(0);
    }

    private static long Align(long offset) => offset / SliceBytes * SliceBytes;

    private bool SpanCovered(long from, long to) => Uncovered(from, to) < 0;

    private long Uncovered(long from, long to)
    {
        var at = from;
        while (at < to)
        {
            var run = Contiguous(at);
            if (run <= 0)
                return at;
            at += run;
        }

        return -1;
    }

    private long Contiguous(long position)
    {
        foreach (var (start, end) in _covered)
        {
            if (position >= start && position < end)
                return end - position;
        }

        return 0;
    }

    private void AddCovered(long start, long end)
    {
        if (end <= start)
            return;

        _covered.Add((start, end));
        _covered.Sort((left, right) => left.Start.CompareTo(right.Start));
        for (var i = 0; i < _covered.Count - 1;)
        {
            var (firstStart, firstEnd) = _covered[i];
            var (secondStart, secondEnd) = _covered[i + 1];
            if (secondStart > firstEnd)
            {
                i++;
                continue;
            }

            _covered[i] = (firstStart, Math.Max(firstEnd, secondEnd));
            _covered.RemoveAt(i + 1);
        }
    }

    private int ParseInt(int offset, int width)
    {
        var text = System.Text.Encoding.ASCII.GetString(_data, offset, width).Trim();
        return int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : -1;
    }

    private sealed class View : Stream
    {
        private readonly FillingFile _file;
        private long _position;

        public View(FillingFile file) => _file = file;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => _file.Length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_position < 0 || _position > _file.Length)
                return 0;

            int count;
            lock (_file._gate)
            {
                var have = _file.Contiguous(_position);
                count = (int)Math.Min(buffer.Length, have);
                if (count <= 0)
                    return 0;
                _file._data.AsSpan((int)_position, count).CopyTo(buffer);
            }

            _position += count;
            return count;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var next = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            if (next < 0)
                throw new IOException("Позиция в файле ушла раньше начала.");
            _position = next;
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

public sealed class DownloadHold : IDisposable
{
    public DownloadHold(FillingFile file, Stream view)
    {
        File = file;
        View = view;
    }

    public FillingFile File { get; }

    public Stream View { get; }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        View.Dispose();
        File.Dispose();
    }
}
