namespace Scanlink.Signal;

/// <summary>Пара биполяра: первое имя минус второе.</summary>
public readonly record struct MontagePair(string Grid1, string Grid2)
{
    public string Label => Grid1 + "-" + Grid2;
}

public readonly record struct NamedChannel(int Index, string Label, double SampleRateHz);

/// <summary>Готовое отведение: один канал файла или разность двух.</summary>
public readonly record struct DerivedPair(string Label, int Grid1, int Grid2, double SampleRateHz);

/// <summary>
/// Монтажи схемы «Стандартная 21». Пары взяты из редактора врача.
/// Электрода, которого нет в файле, в паре нет: такая пара пропускается.
/// </summary>
public static class Montage
{
    public const string Monopolar = "monopolar";
    public const string Longitudinal = "longitudinal";
    public const string Transverse = "transverse";

    private static readonly string[] References = ["A1", "A2", "M1", "M2", "REF", "AV", "AVG"];

    public static IReadOnlyList<MontagePair> LongitudinalPairs { get; } =
    [
        new("Fpz", "Fz"),
        new("Fp1", "F7"),
        new("F7", "T3"),
        new("T3", "T5"),
        new("T5", "O1"),
        new("Fp2", "F8"),
        new("F8", "T4"),
        new("T4", "T6"),
        new("T6", "O2"),
        new("Fz", "Cz"),
        new("Cz", "Pz"),
        new("Pz", "Oz"),
        new("Fp1", "F3"),
        new("F3", "C3"),
        new("C3", "P3"),
        new("P3", "O1"),
        new("Fp2", "F4"),
        new("F4", "C4"),
        new("C4", "P4"),
        new("P4", "O2"),
    ];

    public static IReadOnlyList<MontagePair> TransversePairs { get; } =
    [
        new("Fpz", "Fz"),
        new("Fp1", "F7"),
        new("Fp2", "F8"),
        new("Fp2", "F4"),
        new("F3", "F7"),
        new("Fpz", "Fp1"),
        new("Fpz", "Fp2"),
        new("Fz", "F3"),
        new("Fz", "F4"),
        new("F4", "F8"),
        new("P3", "T5"),
        new("Pz", "P3"),
        new("Pz", "P4"),
        new("P4", "T6"),
        new("Oz", "O2"),
        new("Oz", "O1"),
        new("O1", "T5"),
        new("O2", "T6"),
        new("Cz", "C4"),
        new("C4", "T4"),
        new("Cz", "C3"),
        new("C3", "T3"),
    ];

    public static IReadOnlyList<MontagePair> Pairs(string montage) => montage switch
    {
        Longitudinal => LongitudinalPairs,
        Transverse => TransversePairs,
        _ => [],
    };

    /// <summary>
    /// Строки ленты. На биполяре сначала пары ЭЭГ, поликанал — отдельной нижней строкой.
    /// </summary>
    public static IReadOnlyList<DerivedPair> Arrange(string montage, IReadOnlyList<NamedChannel> channels)
    {
        if (Pairs(montage).Count == 0)
        {
            return channels
                .Where(channel => channel.SampleRateHz > 0)
                .Select(channel => new DerivedPair(channel.Label, channel.Index, -1, channel.SampleRateHz))
                .ToArray();
        }

        var derived = Resolve(montage, channels).ToList();
        foreach (var channel in channels)
        {
            if (channel.SampleRateHz <= 0 || !PolyLead.IsNamed(channel.Label))
                continue;
            derived.Add(new DerivedPair(channel.Label, channel.Index, -1, channel.SampleRateHz));
        }

        return derived;
    }

    public static IReadOnlyList<DerivedPair> Resolve(string montage, IReadOnlyList<NamedChannel> channels)
    {
        var pairs = Pairs(montage);
        if (pairs.Count == 0)
            return [];

        var hits = new List<ChannelHit>();
        foreach (var channel in channels)
        {
            if (channel.SampleRateHz <= 0 || PolyLead.IsNamed(channel.Label))
                continue;
            if (TryReadElectrode(channel.Label, out var electrode, out var reference))
                hits.Add(new ChannelHit(channel.Index, channel.SampleRateHz, electrode, reference));
        }

        var derived = new List<DerivedPair>();
        foreach (var pair in pairs)
        {
            if (TryBind(hits, pair, out var lead))
                derived.Add(lead);
        }

        return derived;
    }

    public static void Subtract(double[] grid1, ReadOnlySpan<double> grid2)
    {
        var count = Math.Min(grid1.Length, grid2.Length);
        for (var i = 0; i < count; i++)
        {
            grid1[i] = double.IsNaN(grid1[i]) || double.IsNaN(grid2[i])
                ? double.NaN
                : grid1[i] - grid2[i];
        }

        for (var i = count; i < grid1.Length; i++)
            grid1[i] = double.NaN;
    }

    public static bool TryReadElectrode(string label, out string electrode, out string? reference)
    {
        electrode = "";
        reference = null;
        var text = label.Trim();
        if (text.StartsWith("EEG", StringComparison.OrdinalIgnoreCase)
            && (text.Length == 3 || char.IsWhiteSpace(text[3])))
            text = text[3..].Trim();

        if (text.Length == 0)
            return false;

        var dash = text.IndexOf('-');
        if (dash < 0)
        {
            electrode = text;
            return true;
        }

        if (dash == 0)
            return false;

        var head = text[..dash].Trim();
        var tail = text[(dash + 1)..].Trim();
        if (head.Length == 0 || !IsReference(tail))
            return false;

        electrode = head;
        reference = tail;
        return true;
    }

    private static bool TryBind(List<ChannelHit> hits, MontagePair pair, out DerivedPair derived)
    {
        derived = default;
        ChannelHit? fallbackLeft = null;
        ChannelHit? fallbackRight = null;
        foreach (var left in hits)
        {
            if (!left.Electrode.Equals(pair.Grid1, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var right in hits)
            {
                if (left.Index == right.Index)
                    continue;
                if (!right.Electrode.Equals(pair.Grid2, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Math.Abs(left.SampleRateHz - right.SampleRateHz) > 0.01)
                    continue;
                fallbackLeft ??= left;
                fallbackRight ??= right;
                if (!SameReference(left.Reference, right.Reference))
                    continue;
                derived = new DerivedPair(pair.Label, left.Index, right.Index, left.SampleRateHz);
                return true;
            }
        }

        if (fallbackLeft is ChannelHit first && fallbackRight is ChannelHit second)
        {
            derived = new DerivedPair(pair.Label, first.Index, second.Index, first.SampleRateHz);
            return true;
        }

        return false;
    }

    private static bool SameReference(string? left, string? right) =>
        string.Equals(left ?? "", right ?? "", StringComparison.OrdinalIgnoreCase);

    private static bool IsReference(string tail)
    {
        foreach (var reference in References)
        {
            if (tail.Equals(reference, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private readonly record struct ChannelHit(int Index, double SampleRateHz, string Electrode, string? Reference);
}
