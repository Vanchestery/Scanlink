namespace Scanlink.Signal;

/// <summary>
/// Высота дорожки так, чтобы все каналы поместились в видимую область.
/// Больше комфортных 42 пикселей дорожка не растёт: пустое место остаётся под лентой.
/// </summary>
public static class ChannelPitch
{
    public const double Comfortable = 42;

    public static double Fit(int viewportPx, int channels)
    {
        if (viewportPx <= 0 || channels <= 0)
            return Comfortable;

        var fitted = Math.Floor(viewportPx / (double)channels);
        return Math.Max(1, Math.Min(Comfortable, fitted));
    }
}
