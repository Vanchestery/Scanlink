namespace Scanlink.Signal;

/// <summary>
/// Высота дорожки на всю видимую область: каналов много — ряд ниже,
/// каналов мало — ряд выше, пустой полосы под лентой нет.
/// </summary>
public static class ChannelPitch
{
    public const double Comfortable = 42;

    public static double Fit(int viewportPx, int channels)
    {
        if (viewportPx <= 0 || channels <= 0)
            return Comfortable;

        return Math.Max(1, Math.Floor(viewportPx / (double)channels));
    }
}
