namespace Scanlink.Signal;

/// <summary>Мощность полос одного канала за пробу. Амплитуда — как у синуса той же мощности.</summary>
public readonly record struct BandPowers(
    double DeltaUv,
    double ThetaUv,
    double AlphaUv,
    double BetaUv,
    double SlowPercent,
    double? SlowHz,
    double AlphaPercent,
    double? AlphaHz)
{
    public double Amplitude(int band) => band switch
    {
        0 => DeltaUv,
        1 => ThetaUv,
        2 => AlphaUv,
        3 => BetaUv,
        _ => 0,
    };
}

public static class RhythmSpectrum
{
    public static BandPowers? Measure(ReadOnlySpan<double> samples, double sampleRateHz)
    {
        if (sampleRateHz < 4)
            return null;

        var run = LongestFinite(samples);
        var epoch = EpochLength(run.Length, sampleRateHz);
        if (epoch == 0)
            return null;

        var re = new double[epoch];
        var im = new double[epoch];
        var window = Hann(epoch);
        var windowPower = 0.0;
        foreach (var weight in window)
            windowPower += weight * weight;

        var bins = epoch / 2;
        var power = new double[bins];
        var epochs = 0;
        for (var start = 0; start + epoch <= run.Length; start += epoch / 2)
        {
            var mean = 0.0;
            for (var i = 0; i < epoch; i++)
                mean += run[start + i];
            mean /= epoch;

            for (var i = 0; i < epoch; i++)
            {
                re[i] = (run[start + i] - mean) * window[i];
                im[i] = 0;
            }

            Forward(re, im);
            for (var k = 1; k < bins; k++)
                power[k] += 2 * (re[k] * re[k] + im[k] * im[k]) / (windowPower * epoch);
            epochs++;
        }

        if (epochs == 0 || windowPower <= 0)
            return null;

        for (var k = 1; k < bins; k++)
            power[k] /= epochs;

        var df = sampleRateHz / epoch;
        return Fold(power, df);
    }

    private static BandPowers Fold(double[] power, double df)
    {
        double delta = 0, theta = 0, alpha = 0, beta = 0, slow = 0, total = 0;
        double slowMoment = 0, alphaPeak = 0, alphaHz = 0;
        var alphaSeen = false;
        for (var k = 1; k < power.Length; k++)
        {
            var hz = k * df;
            var bin = power[k];
            if (RhythmBands.Total.Contains(hz))
                total += bin;
            if (RhythmBands.Delta.Contains(hz))
                delta += bin;
            if (RhythmBands.Theta.Contains(hz))
                theta += bin;
            if (RhythmBands.Alpha.Contains(hz))
            {
                alpha += bin;
                if (!alphaSeen || bin > alphaPeak)
                {
                    alphaPeak = bin;
                    alphaHz = hz;
                    alphaSeen = true;
                }
            }

            if (RhythmBands.Beta.Contains(hz))
                beta += bin;
            if (RhythmBands.Slow.Contains(hz))
            {
                slow += bin;
                slowMoment += hz * bin;
            }
        }

        var slowHz = slow > 0 ? slowMoment / slow : (double?)null;
        var dominant = alphaSeen && alpha > 0 ? alphaHz : (double?)null;
        var slowPercent = total > 0 ? 100 * slow / total : 0;
        var alphaPercent = total > 0 ? 100 * alpha / total : 0;
        return new BandPowers(
            Peak(delta),
            Peak(theta),
            Peak(alpha),
            Peak(beta),
            slowPercent,
            slowHz,
            alphaPercent,
            dominant);
    }

    private static double Peak(double meanSquare) => meanSquare <= 0 ? 0 : Math.Sqrt(2 * meanSquare);

    private static int EpochLength(int samples, double sampleRateHz)
    {
        var floor = (int)Math.Ceiling(sampleRateHz * 2);
        var cap = Math.Min(samples, (int)Math.Round(sampleRateHz * 8));
        var epoch = 1;
        while (epoch * 2 <= cap)
            epoch *= 2;
        return epoch >= floor ? epoch : 0;
    }

    private static double[] LongestFinite(ReadOnlySpan<double> samples)
    {
        var bestStart = 0;
        var best = 0;
        var start = 0;
        var length = 0;
        for (var i = 0; i <= samples.Length; i++)
        {
            var finite = i < samples.Length && !double.IsNaN(samples[i]) && !double.IsInfinity(samples[i]);
            if (finite)
            {
                if (length == 0)
                    start = i;
                length++;
                continue;
            }

            if (length > best)
            {
                best = length;
                bestStart = start;
            }

            length = 0;
        }

        var run = new double[best];
        if (best > 0)
            samples.Slice(bestStart, best).CopyTo(run);
        return run;
    }

    private static double[] Hann(int count)
    {
        var window = new double[count];
        for (var i = 0; i < count; i++)
            window[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / count));
        return window;
    }

    private static void Forward(double[] re, double[] im)
    {
        var n = re.Length;
        var j = 0;
        for (var i = 1; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            var wlenRe = Math.Cos(ang);
            var wlenIm = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                var wRe = 1.0;
                var wIm = 0.0;
                var half = len / 2;
                for (var k = 0; k < half; k++)
                {
                    var uRe = re[i + k];
                    var uIm = im[i + k];
                    var vRe = re[i + k + half] * wRe - im[i + k + half] * wIm;
                    var vIm = re[i + k + half] * wIm + im[i + k + half] * wRe;
                    re[i + k] = uRe + vRe;
                    im[i + k] = uIm + vIm;
                    re[i + k + half] = uRe - vRe;
                    im[i + k + half] = uIm - vIm;
                    var nextRe = wRe * wlenRe - wIm * wlenIm;
                    wIm = wRe * wlenIm + wIm * wlenRe;
                    wRe = nextRe;
                }
            }
        }
    }
}
