namespace Scanlink.Signal;

public enum RhythmRegion
{
    Anterior,
    Central,
    Posterior,
}

public enum RhythmSide
{
    Left,
    Right,
    Midline,
}

/// <summary>Полосы ритмов. Края входят в полосу.</summary>
public readonly record struct RhythmSpan(double LowHz, double HighHz)
{
    public bool Contains(double hz) => hz >= LowHz && hz <= HighHz;
}

public static class RhythmBands
{
    public static RhythmSpan Delta { get; } = new(0.5, 3);

    public static RhythmSpan Theta { get; } = new(4, 7);

    public static RhythmSpan Alpha { get; } = new(8, 14);

    public static RhythmSpan Beta { get; } = new(15, 30);

    public static RhythmSpan Slow { get; } = new(0.5, 5);

    /// <summary>Знаменатель индекса: от нижней дельты до верхней беты.</summary>
    public static RhythmSpan Total { get; } = new(0.5, 30);

    public static RhythmHits At(double hz) => new(
        Delta.Contains(hz),
        Theta.Contains(hz),
        Alpha.Contains(hz),
        Beta.Contains(hz),
        Slow.Contains(hz));
}

public readonly record struct RhythmHits(bool Delta, bool Theta, bool Alpha, bool Beta, bool Slow);

/// <summary>
/// Схема 10–20 для таблиц ритма. Нечётный номер — левое полушарие (S), чётный — правое (D).
/// Средняя линия (z) входит в амплитуду области и не входит в асимметрию.
/// </summary>
public static class RhythmMap
{
    private static readonly Dictionary<string, (RhythmRegion Region, RhythmSide Side)> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Fp1"] = (RhythmRegion.Anterior, RhythmSide.Left),
        ["Fpz"] = (RhythmRegion.Anterior, RhythmSide.Midline),
        ["Fp2"] = (RhythmRegion.Anterior, RhythmSide.Right),
        ["F7"] = (RhythmRegion.Anterior, RhythmSide.Left),
        ["F3"] = (RhythmRegion.Anterior, RhythmSide.Left),
        ["Fz"] = (RhythmRegion.Anterior, RhythmSide.Midline),
        ["F4"] = (RhythmRegion.Anterior, RhythmSide.Right),
        ["F8"] = (RhythmRegion.Anterior, RhythmSide.Right),
        ["T3"] = (RhythmRegion.Central, RhythmSide.Left),
        ["C3"] = (RhythmRegion.Central, RhythmSide.Left),
        ["Cz"] = (RhythmRegion.Central, RhythmSide.Midline),
        ["C4"] = (RhythmRegion.Central, RhythmSide.Right),
        ["T4"] = (RhythmRegion.Central, RhythmSide.Right),
        ["T5"] = (RhythmRegion.Posterior, RhythmSide.Left),
        ["P3"] = (RhythmRegion.Posterior, RhythmSide.Left),
        ["Pz"] = (RhythmRegion.Posterior, RhythmSide.Midline),
        ["P4"] = (RhythmRegion.Posterior, RhythmSide.Right),
        ["T6"] = (RhythmRegion.Posterior, RhythmSide.Right),
        ["O1"] = (RhythmRegion.Posterior, RhythmSide.Left),
        ["Oz"] = (RhythmRegion.Posterior, RhythmSide.Midline),
        ["O2"] = (RhythmRegion.Posterior, RhythmSide.Right),
    };

    public static bool TryPlace(string label, out RhythmRegion region, out RhythmSide side)
    {
        region = default;
        side = default;
        if (!Montage.TryReadElectrode(label, out var electrode, out _))
            return false;
        if (Dropped(electrode))
            return false;
        if (!Places.TryGetValue(electrode, out var place))
            return false;
        region = place.Region;
        side = place.Side;
        return true;
    }

    private static bool Dropped(string electrode)
    {
        if (electrode.Equals("A1", StringComparison.OrdinalIgnoreCase)
            || electrode.Equals("A2", StringComparison.OrdinalIgnoreCase)
            || electrode.Equals("SpO2", StringComparison.OrdinalIgnoreCase)
            || electrode.Equals("RESP", StringComparison.OrdinalIgnoreCase))
            return true;

        return electrode.Length == 2
            && (electrode[0] is 'D' or 'd')
            && electrode[1] is >= '1' and <= '8';
    }
}
