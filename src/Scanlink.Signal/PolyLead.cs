using System.Globalization;
using System.Text.RegularExpressions;

namespace Scanlink.Signal;

/// <summary>
/// Вспомогательный канал: не ЭЭГ. Имя из файла, как его пишет прибор:
/// SpO2, ЭКГ, ЭМГ, либо короткая марка D1, D2, R1, R2.
/// </summary>
public static partial class PolyLead
{
    public static bool IsNamed(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;

        var name = label.Trim();
        if (Name().IsMatch(name))
            return true;
        return Mark().IsMatch(name);
    }

    /// <summary>
    /// Срез только для рисунка пульсовой волны. В файле она часто ступенька между двумя краями.
    /// 2,5 Гц растягивает подъём на заметную долю удара, иначе на ленте остаётся обрыв.
    /// Частоту ударов считают по сырым отсчётам, не по этой кривой.
    /// </summary>
    public const double PulseDisplayLowPassHz = 2.5;

    /// <summary>По этой кривой считают частоту ударов: пульсовая волна или ЭКГ, не ЭМГ.</summary>
    public static bool CountsPulse(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;
        var name = label.Trim();
        return Pulse().IsMatch(name) || Ecg().IsMatch(name);
    }

    /// <summary>Сглаживать для рисунка только ступеньку пульса. Зубец ЭКГ от этого среза расползается.</summary>
    public static bool RoundsForDisplay(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;
        return Pulse().IsMatch(label.Trim());
    }

    public static bool IsEcg(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            return false;
        return Ecg().IsMatch(label.Trim());
    }

    [GeneratedRegex(@"spo2|sao2|spo₂|pleth|ppg|pulse|пульс", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pulse();

    [GeneratedRegex(@"ecg|ekg|экг|(^|[^0-9A-Za-zА-Яа-яЁё])D[1-8](?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ecg();

    [GeneratedRegex(@"spo2|sao2|spo₂|pleth|ppg|pulse|пульс|ecg|ekg|экг|emg|эмг|resp|дыхание", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    [GeneratedRegex(@"(^|[^0-9A-Za-zА-Яа-яЁё])[DR][1-8](?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mark();
}

/// <summary>Напряжение поликанала в микровольтах, как у ЭЭГ.</summary>
public static class PolyVoltage
{
    /// <summary>Сколько микровольт в одной единице файла. Пусто, если это не напряжение.</summary>
    public static double? MicrovoltsPerUnit(string? dimension)
    {
        var text = (dimension ?? "").Trim();
        if (text.Length == 0)
            return null;
        if (Is(text, "uV", "µV", "μV", "мкВ"))
            return 1;
        if (Is(text, "mV", "мВ"))
            return 1_000;
        if (Is(text, "V", "В"))
            return 1_000_000;
        return null;
    }

    public static void ToMicrovolts(Span<double> samples, double microvoltsPerUnit)
    {
        if (microvoltsPerUnit == 1 || double.IsNaN(microvoltsPerUnit) || double.IsInfinity(microvoltsPerUnit))
            return;

        for (var i = 0; i < samples.Length; i++)
            samples[i] *= microvoltsPerUnit;
    }

    private static bool Is(string text, params string[] names)
    {
        foreach (var name in names)
        {
            if (text.Equals(name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}

/// <summary>Шкала поликанала в микровольтах на миллиметр. 1 — кривая заполняет свою строку.</summary>
public static class PolyScale
{
    public static double Swing(ReadOnlySpan<double> samples)
    {
        var values = new List<float>();
        foreach (var sample in samples)
        {
            if (double.IsNaN(sample) || double.IsInfinity(sample))
                continue;
            values.Add((float)sample);
        }

        if (values.Count < 4)
            return 0;

        values.Sort();
        var low = values[Index(values.Count, 0.02)];
        var high = values[Index(values.Count, 0.98)];
        return Math.Max(0, high - low);
    }

    /// <summary>
    /// Единицы на миллиметр, при которых размах волны занимает половину строки.
    /// Сверху и снизу остаётся воздух, кривая не упирается в соседние каналы.
    /// </summary>
    public static double ForSwing(double peakToPeak, double pitchPx, double pixelsPerMillimetre)
    {
        if (peakToPeak < 1e-9 || double.IsNaN(peakToPeak) || double.IsInfinity(peakToPeak))
            peakToPeak = 1;

        var rowMm = pitchPx / Math.Max(1, pixelsPerMillimetre);
        if (rowMm < 0.4)
            rowMm = 0.4;
        return peakToPeak / (rowMm * 0.5);
    }

    private static int Index(int count, double fraction) =>
        Math.Clamp((int)Math.Round((count - 1) * fraction, MidpointRounding.AwayFromZero), 0, count - 1);

    public static double Fit(double physicalMin, double physicalMax, double pitchPx, double pixelsPerMillimetre)
    {
        var reach = Math.Max(Math.Abs(physicalMin), Math.Abs(physicalMax));
        if (reach < 1e-9 || double.IsNaN(reach) || double.IsInfinity(reach))
            reach = 1;

        var halfMm = pitchPx / 2 / Math.Max(1, pixelsPerMillimetre);
        if (halfMm < 0.2)
            halfMm = 0.2;
        return reach / halfMm;
    }

    public static double[] Steps(double fit)
    {
        if (fit <= 0 || double.IsNaN(fit) || double.IsInfinity(fit))
            fit = 1;

        var list = new List<double>();
        var start = Math.Pow(10, Math.Floor(Math.Log10(fit)) - 1);
        for (var decade = start; decade <= fit * 20 + 1e-9; decade *= 10)
        {
            foreach (var anchor in new[] { 1d, 2, 5 })
            {
                var value = anchor * decade;
                if (value >= fit / 8 && value <= fit * 8)
                    list.Add(value);
            }
        }

        if (list.Count == 0)
            list.Add(fit);
        return list.ToArray();
    }

    public static double AtLeast(double fit, IReadOnlyList<double> steps)
    {
        double? chosen = null;
        foreach (var step in steps)
        {
            if (step + 1e-6 >= fit && (chosen is null || step < chosen))
                chosen = step;
        }

        return chosen ?? (steps.Count == 0 ? fit : steps[^1]);
    }

    public static double Nearest(double fit, IReadOnlyList<double> steps)
    {
        var best = steps[0];
        var bestGap = double.PositiveInfinity;
        foreach (var step in steps)
        {
            var gap = Math.Abs(Math.Log(step) - Math.Log(Math.Max(fit, 1e-9)));
            if (gap < bestGap)
            {
                best = step;
                bestGap = gap;
            }
        }

        return best;
    }

    public static string Format(double value)
    {
        var russian = CultureInfo.GetCultureInfo("ru-RU");
        return value.ToString("#,0.##", russian);
    }
}

/// <summary>Частота пульса по переходам кривой. Плоская линия частоту не даёт.</summary>
public static class PulseRate
{
    public static int? BeatsPerMinute(ReadOnlySpan<double> samples, double sampleRateHz)
    {
        if (samples.Length < 4 || sampleRateHz < 1)
            return null;

        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        var count = 0;
        foreach (var sample in samples)
        {
            if (double.IsNaN(sample))
                continue;
            count++;
            if (sample < min)
                min = sample;
            if (sample > max)
                max = sample;
        }

        if (count < 4 || !(max > min))
            return null;

        var span = max - min;
        var low = min + span * 0.25;
        var high = min + span * 0.75;
        var minGap = Math.Max(1, (int)Math.Round(sampleRateHz * 0.25, MidpointRounding.AwayFromZero));
        var rising = new List<int>();
        var armed = true;
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = samples[i];
            if (double.IsNaN(sample))
            {
                armed = true;
                continue;
            }

            if (sample <= low)
                armed = true;
            else if (armed && sample >= high && (rising.Count == 0 || i - rising[^1] >= minGap))
            {
                rising.Add(i);
                armed = false;
            }
        }

        if (rising.Count < 3)
            return null;

        var intervals = new double[rising.Count - 1];
        for (var i = 1; i < rising.Count; i++)
            intervals[i - 1] = (rising[i] - rising[i - 1]) / sampleRateHz;
        Array.Sort(intervals);
        var median = intervals[intervals.Length / 2];
        if (median is < 0.25 or > 3)
            return null;

        var bpm = (int)Math.Round(60 / median, MidpointRounding.AwayFromZero);
        return bpm is >= 20 and <= 240 ? bpm : null;
    }

    /// <summary>
    /// Частота по зубцам ЭКГ. Порог берётся не от самого высокого всплеска,
    /// а от крутизны типичного комплекса, иначе один артефакт прячет остальные удары.
    /// </summary>
    public static int? FromEcg(ReadOnlySpan<double> samples, double sampleRateHz)
    {
        if (samples.Length < 8 || sampleRateHz < 1)
            return null;

        var slope = new double[samples.Length];
        for (var i = 1; i < samples.Length; i++)
        {
            if (double.IsNaN(samples[i]) || double.IsNaN(samples[i - 1]))
                continue;
            var step = samples[i] - samples[i - 1];
            slope[i] = step * step;
        }

        var window = Math.Max(1, (int)Math.Round(sampleRateHz * 0.08, MidpointRounding.AwayFromZero));
        var energy = new double[samples.Length];
        double acc = 0;
        for (var i = 0; i < slope.Length; i++)
        {
            acc += slope[i];
            if (i >= window)
                acc -= slope[i - window];
            energy[i] = acc / window;
        }

        var levels = new List<double>(energy.Length);
        foreach (var value in energy)
        {
            if (value > 0)
                levels.Add(value);
        }

        if (levels.Count < 8)
            return null;
        levels.Sort();
        var gate = levels[(int)(levels.Count * 0.97)] * 0.35;
        if (gate <= 0)
            return null;

        var minGap = Math.Max(1, (int)Math.Round(sampleRateHz * 0.25, MidpointRounding.AwayFromZero));
        var beats = new List<int>();
        var above = false;
        var last = -minGap;
        for (var i = 1; i < energy.Length - 1; i++)
        {
            if (energy[i] < gate)
            {
                above = false;
                continue;
            }

            if (above || i - last < minGap)
                continue;
            if (energy[i] >= energy[i - 1] && energy[i] >= energy[i + 1])
            {
                beats.Add(i);
                last = i;
                above = true;
            }
        }

        if (beats.Count < 3)
            return null;

        var intervals = new double[beats.Count - 1];
        for (var i = 1; i < beats.Count; i++)
            intervals[i - 1] = (beats[i] - beats[i - 1]) / sampleRateHz;
        Array.Sort(intervals);
        var median = intervals[intervals.Length / 2];
        if (median is < 0.25 or > 3)
            return null;

        var bpm = (int)Math.Round(60 / median, MidpointRounding.AwayFromZero);
        return bpm is >= 20 and <= 240 ? bpm : null;
    }
}
