namespace Scanlink.Edf;

/// <summary>Один сигнал из заголовка. Это описание канала, не сами отсчёты.</summary>
public sealed class EdfSignal
{
    public required int Index { get; init; }

    public required string Label { get; init; }

    public required string Transducer { get; init; }

    /// <summary>Единица измерения, как в файле: uV, mV, V и так далее.</summary>
    public required string Dimension { get; init; }

    public required double PhysicalMin { get; init; }

    public required double PhysicalMax { get; init; }

    public required int DigitalMin { get; init; }

    public required int DigitalMax { get; init; }

    public required string Prefiltering { get; init; }

    public required int SamplesPerRecord { get; init; }

    /// <summary>
    /// Частота в герцах. Пусто у канала аннотаций и у файла, где длина блока равна нулю:
    /// делить отсчёты на ноль нельзя, времени у такого сигнала нет.
    /// </summary>
    public double? SampleRateHz { get; init; }

    /// <summary>Канал EDF Annotations или BDF Annotations. В нём текст, а не кривая.</summary>
    public required bool IsAnnotation { get; init; }
}
