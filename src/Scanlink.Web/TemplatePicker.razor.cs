using Microsoft.AspNetCore.Components;

namespace Scanlink.Web;

public partial class TemplatePicker
{
    internal const string FormSection = "scanlink-template-form";

    private readonly List<DoctorTemplateItem> templates = [];
    private string selected = "";
    private bool formOpen;
    private bool editing;
    private bool saving;
    private string formName = "";
    private string formConclusion = "";
    private string? formError;

    [Inject]
    private DoorClient Door { get; set; } = default!;

    [Parameter]
    public ReportDraft Draft { get; set; } = default!;

    [Parameter]
    public EventCallback Changed { get; set; }

    protected override async Task OnInitializedAsync() => await Reload();

    private void OpenCreate()
    {
        formOpen = true;
        editing = false;
        saving = false;
        formName = "";
        formConclusion = "";
        formError = null;
    }

    private void OpenEdit()
    {
        var found = templates.FirstOrDefault(item => item.Name == selected);
        if (found is null)
            return;
        formOpen = true;
        editing = true;
        saving = false;
        formName = found.Name;
        formConclusion = found.Conclusion;
        formError = null;
    }

    private void CloseForm()
    {
        formOpen = false;
        saving = false;
        formName = "";
        formConclusion = "";
        formError = null;
    }

    private async Task Choose(ChangeEventArgs args)
    {
        selected = args.Value?.ToString() ?? "";
        var found = templates.FirstOrDefault(item => item.Name == selected);
        if (found is null)
            return;
        Draft.Conclusion = found.Conclusion;
        Draft.SavedName = found.Name;
        await Changed.InvokeAsync();
    }

    private async Task Save()
    {
        if (saving)
            return;
        formError = null;
        var name = editing ? formName : formName.Trim();
        var text = formConclusion.Trim();
        if (!editing && name.Length == 0)
        {
            formError = "Введите имя шаблона.";
            return;
        }

        saving = true;
        var error = editing
            ? await Door.UpdateTemplate(name, text)
            : await Door.CreateTemplate(name, text);
        saving = false;
        if (error is not null)
        {
            formError = error switch
            {
                "taken" => "Шаблон с таким именем уже есть.",
                "name" => "Введите имя шаблона.",
                "text" => "Текст заключения слишком длинный.",
                _ => "Не удалось сохранить шаблон.",
            };
            return;
        }

        await Reload();
        selected = name;
        var found = templates.FirstOrDefault(item => item.Name == selected);
        if (found is not null)
        {
            Draft.Conclusion = found.Conclusion;
            Draft.SavedName = found.Name;
        }

        CloseForm();
        await Changed.InvokeAsync();
    }

    private async Task Reload()
    {
        var desk = await Door.LoadDesk();
        templates.Clear();
        if (desk?.Templates is not null)
        {
            foreach (var item in desk.Templates)
            {
                if (!string.IsNullOrWhiteSpace(item.Name))
                    templates.Add(item);
            }
        }

        if (templates.All(item => item.Name != selected))
            selected = "";
    }
}
