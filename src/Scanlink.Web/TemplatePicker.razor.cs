using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Scanlink.Web;

public partial class TemplatePicker
{
    private const string SavedPrefix = "saved:";

    private readonly List<SavedProtocolTemplate> templates = [];
    private IJSObjectReference? module;
    private string draftName = "";
    private string? notice;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Parameter]
    public ReportDraft Draft { get; set; } = default!;

    [Parameter]
    public EventCallback Changed { get; set; }

    private string Selection =>
        Draft.SavedName is { Length: > 0 } name ? SavedValue(name) : Draft.CatalogId;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
            return;

        module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js?v=15");
        var json = await module.InvokeAsync<string>("loadProtocolTemplates");
        templates.Clear();
        templates.AddRange(ProtocolTemplates.Read(json));
        StateHasChanged();
    }

    private async Task Choose(ChangeEventArgs args)
    {
        notice = null;
        var value = args.Value?.ToString() ?? "";
        if (value.StartsWith(SavedPrefix, StringComparison.Ordinal))
        {
            var name = value[SavedPrefix.Length..];
            var found = templates.FirstOrDefault(item => item.Name == name);
            if (found is not null)
                Draft.Apply(found);
        }
        else
        {
            Draft.CatalogId = ProtocolCatalogs.ById(value).Id;
            Draft.SavedName = null;
        }

        await Changed.InvokeAsync();
    }

    private async Task Save()
    {
        notice = null;
        var name = draftName.Trim();
        if (name.Length == 0)
        {
            notice = "Введите имя шаблона.";
            return;
        }

        var catalog = Draft.Catalog;
        var stored = new SavedProtocolTemplate
        {
            Name = name,
            CatalogId = catalog.Id,
            Conclusion = Draft.Conclusion,
            Answers = catalog.Fields.ToDictionary(field => field.Key, field => Draft.Answer(field.Key)),
        };
        var index = templates.FindIndex(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        if (index >= 0)
            templates[index] = stored;
        else
            templates.Add(stored);

        Draft.SavedName = name;
        if (module is not null)
            await module.InvokeVoidAsync("saveProtocolTemplates", ProtocolTemplates.Write(templates));
        notice = index >= 0 ? "Шаблон обновлён." : "Шаблон сохранён в этом браузере.";
        await Changed.InvokeAsync();
    }

    private static string SavedValue(string name) => SavedPrefix + name;

    public async ValueTask DisposeAsync()
    {
        if (module is not null)
            await module.DisposeAsync();
    }
}
