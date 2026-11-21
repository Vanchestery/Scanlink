namespace Scanlink.Edf;

/// <summary>Какой из вариантов EDF/BDF лежит в файле.</summary>
public enum EdfFileKind
{
    /// <summary>Классический EDF: поле reserved пустое, канала аннотаций нет.</summary>
    ClassicEdf,

    /// <summary>Непрерывный EDF+. Время записи равно числу блоков, умноженному на длину блока.</summary>
    EdfPlusC,

    /// <summary>Прерывистый EDF+. Настоящее время каждого блока записано в его первой аннотации, между блоками бывают дырки.</summary>
    EdfPlusD,

    /// <summary>BDF без плюса: 24 бита на отсчёт, без аннотаций.</summary>
    Bdf,

    /// <summary>Непрерывный BDF+.</summary>
    BdfPlusC,

    /// <summary>Прерывистый BDF+.</summary>
    BdfPlusD,
}
