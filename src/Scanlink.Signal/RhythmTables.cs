using System.Globalization;

namespace Scanlink.Signal;

public readonly record struct RhythmLead(RhythmRegion Region, RhythmSide Side, BandPowers Powers);

/// <summary>Одна проба. Пустая ячейка — null: канала в этой клетке не было.</summary>
public sealed class ProbeRhythm
{
    public required string Name { get; init; }

    public double?[] Anterior { get; init; } = new double?[4];

    public double?[] Central { get; init; } = new double?[4];

    public double?[] Posterior { get; init; } = new double?[4];

    public string?[] Asymmetry { get; init; } = new string?[4];

    public string?[] AnteriorSlow { get; init; } = new string?[2];

    public string?[] CentralSlow { get; init; } = new string?[2];

    public string?[] PosteriorSlow { get; init; } = new string?[2];

    public string?[] AnteriorAlpha { get; init; } = new string?[2];

    public string?[] CentralAlpha { get; init; } = new string?[2];

    public string?[] PosteriorAlpha { get; init; } = new string?[2];

    public double?[] Amplitude(RhythmRegion region) => region switch
    {
        RhythmRegion.Central => Central,
        RhythmRegion.Posterior => Posterior,
        _ => Anterior,
    };

    public string?[] Slow(RhythmRegion region) => region switch
    {
        RhythmRegion.Central => CentralSlow,
        RhythmRegion.Posterior => PosteriorSlow,
        _ => AnteriorSlow,
    };

    public string?[] Alpha(RhythmRegion region) => region switch
    {
        RhythmRegion.Central => CentralAlpha,
        RhythmRegion.Posterior => PosteriorAlpha,
        _ => AnteriorAlpha,
    };
}

public static class RhythmTables
{
    public const string AmplitudeTitle = "Средняя амплитуда ритма, мкВ";

    public const string AsymmetryTitle = "Межполушарная асимметрия";

    public const string SlowTitle = "Индекс и частота медленноволновой активности (0.5–5 Гц)";

    public const string AlphaTitle = "Индекс и доминирующая частота альфа-ритма";

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static ProbeRhythm Compose(string name, IReadOnlyList<RhythmLead> leads)
    {
        var row = new ProbeRhythm { Name = name };
        foreach (var region in new[] { RhythmRegion.Anterior, RhythmRegion.Central, RhythmRegion.Posterior })
        {
            var cells = row.Amplitude(region);
            for (var band = 0; band < 4; band++)
            {
                var bandIndex = band;
                cells[band] = Mean(leads.Where(lead => lead.Region == region).Select(lead => lead.Powers.Amplitude(bandIndex)));
            }

            row.Slow(region)[0] = Index(leads, region, RhythmSide.Left, slow: true);
            row.Slow(region)[1] = Index(leads, region, RhythmSide.Right, slow: true);
            row.Alpha(region)[0] = Index(leads, region, RhythmSide.Left, slow: false);
            row.Alpha(region)[1] = Index(leads, region, RhythmSide.Right, slow: false);
        }

        for (var band = 0; band < 4; band++)
        {
            var bandIndex = band;
            var left = Mean(leads.Where(lead => lead.Side == RhythmSide.Left).Select(lead => lead.Powers.Amplitude(bandIndex)));
            var right = Mean(leads.Where(lead => lead.Side == RhythmSide.Right).Select(lead => lead.Powers.Amplitude(bandIndex)));
            row.Asymmetry[band] = Asymmetry(left, right);
        }

        return row;
    }

    public static string Microvolts(double? value) =>
        value is double uv ? uv.ToString("0.0", Russian) : "";

    private static string? Index(IReadOnlyList<RhythmLead> leads, RhythmRegion region, RhythmSide side, bool slow)
    {
        var chosen = leads.Where(lead => lead.Region == region && lead.Side == side).ToArray();
        if (chosen.Length == 0)
            return null;

        var percent = slow
            ? Mean(chosen.Select(lead => lead.Powers.SlowPercent))
            : Mean(chosen.Select(lead => lead.Powers.AlphaPercent));
        var hertz = slow
            ? Mean(chosen.Select(lead => lead.Powers.SlowHz).OfType<double>())
            : Mean(chosen.Select(lead => lead.Powers.AlphaHz).OfType<double>());
        if (percent is not double share)
            return null;
        var text = share.ToString("0", Russian) + "%";
        return hertz is double hz ? text + " | " + hz.ToString("0.0", Russian) : text;
    }

    private static string? Asymmetry(double? left, double? right)
    {
        if (left is not double s || right is not double d)
            return null;
        var sum = s + d;
        if (sum <= 0)
            return null;
        var percent = Math.Abs(s - d) / sum * 100;
        var rounded = (int)Math.Round(percent, MidpointRounding.AwayFromZero);
        if (rounded == 0)
            return "0%";
        var side = s > d ? "S>D" : "D>S";
        return rounded.ToString(Russian) + "% (" + side + ")";
    }

    private static double? Mean(IEnumerable<double> values)
    {
        var count = 0;
        double sum = 0;
        foreach (var value in values)
        {
            sum += value;
            count++;
        }

        return count == 0 ? null : sum / count;
    }
}
