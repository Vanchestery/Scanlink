namespace Scanlink.Web;

public sealed record ProtocolCatalog(string Id, string Title, ProtocolGroup[] Groups)
{
    public IEnumerable<ProtocolField> Fields => Groups.SelectMany(group => group.Fields);

    public string ToneOf(string key, string? text)
    {
        var field = Fields.FirstOrDefault(item => item.Key == key);
        return field?.Choices.FirstOrDefault(choice => choice.Text == text)?.Tone ?? "none";
    }
}

public static class ProtocolCatalogs
{
    public const string RoutineId = "routine";

    public const string IcuId = "icu";

    public static readonly ProtocolCatalog Routine = new(
        RoutineId,
        "Описание рутинного ЭЭГ-обследования",
        RoutineCatalog.Groups);

    public static readonly ProtocolCatalog Icu = new(
        IcuId,
        "ЭЭГ в ПИТ и ОРИТ",
        IcuCatalog.Groups);

    public static IEnumerable<ProtocolCatalog> BuiltIn => [Routine, Icu];

    public static ProtocolCatalog ById(string? id) => id == IcuId ? Icu : Routine;

    public static IEnumerable<ProtocolField> AllFields => BuiltIn.SelectMany(catalog => catalog.Fields);
}
