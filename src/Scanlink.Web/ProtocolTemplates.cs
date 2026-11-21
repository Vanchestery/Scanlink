using System.Text.Json;

namespace Scanlink.Web;

public sealed class SavedProtocolTemplate
{
    public string Name { get; set; } = "";

    public string CatalogId { get; set; } = ProtocolCatalogs.RoutineId;

    public string Conclusion { get; set; } = "";

    public Dictionary<string, string> Answers { get; set; } = [];
}

public static class ProtocolTemplates
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static IReadOnlyList<SavedProtocolTemplate> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize<List<SavedProtocolTemplate>>(json, Json)?
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Write(IEnumerable<SavedProtocolTemplate> templates) =>
        JsonSerializer.Serialize(templates.ToArray(), Json);
}
