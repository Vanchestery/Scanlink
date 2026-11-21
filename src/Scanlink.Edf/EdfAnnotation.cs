namespace Scanlink.Edf;

/// <summary>Одна текстовая метка из канала аннотаций. Время в секундах от начала записи.</summary>
public readonly record struct EdfAnnotation(double OnsetSeconds, double? DurationSeconds, string Text);
