namespace Scanlink.Edf;

/// <summary>
/// Кусок одного сигнала в физических единицах.
/// <see cref="Samples"/> идёт с постоянным шагом <see cref="SampleRateHz"/>.
/// NaN означает, что в эту секунду отсчёта нет: дырка EDF+D или край за пределами записи.
/// </summary>
public readonly record struct PhysicalWindow(double StartSeconds, double SampleRateHz, double[] Samples);
