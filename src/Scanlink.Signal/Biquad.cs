namespace Scanlink.Signal;

/// <summary>
/// Одно звено фильтра второго порядка.
/// Уравнение: y = b0·x + b1·x1 + b2·x2 − a1·y1 − a2·y2.
/// </summary>
internal sealed class Biquad
{
    private readonly double b0;
    private readonly double b1;
    private readonly double b2;
    private readonly double a1;
    private readonly double a2;
    private double x1;
    private double x2;
    private double y1;
    private double y2;

    private Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        this.b0 = b0;
        this.b1 = b1;
        this.b2 = b2;
        this.a1 = a1;
        this.a2 = a2;
    }

    public static Biquad LowPass(double frequencyHz, double sampleRateHz)
    {
        var k = Math.Tan(Math.PI * frequencyHz / sampleRateHz);
        var norm = 1 / (1 + Math.Sqrt(2) * k + k * k);
        var b0 = k * k * norm;
        return new Biquad(
            b0,
            2 * b0,
            b0,
            2 * (k * k - 1) * norm,
            (1 - Math.Sqrt(2) * k + k * k) * norm);
    }

    public static Biquad HighPass(double frequencyHz, double sampleRateHz)
    {
        var k = Math.Tan(Math.PI * frequencyHz / sampleRateHz);
        var norm = 1 / (1 + Math.Sqrt(2) * k + k * k);
        return new Biquad(
            norm,
            -2 * norm,
            norm,
            2 * (k * k - 1) * norm,
            (1 - Math.Sqrt(2) * k + k * k) * norm);
    }

    public static Biquad Notch(double frequencyHz, double sampleRateHz, double quality)
    {
        var w0 = 2 * Math.PI * frequencyHz / sampleRateHz;
        var alpha = Math.Sin(w0) / (2 * quality);
        var cos = Math.Cos(w0);
        var a0 = 1 + alpha;
        return new Biquad(
            1 / a0,
            -2 * cos / a0,
            1 / a0,
            -2 * cos / a0,
            (1 - alpha) / a0);
    }

    internal double[] Terms() => [b0, b1, b2, a1, a2];

    public double Process(double x)
    {
        var y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2;
        x2 = x1;
        x1 = x;
        y2 = y1;
        y1 = y;
        return y;
    }
}
