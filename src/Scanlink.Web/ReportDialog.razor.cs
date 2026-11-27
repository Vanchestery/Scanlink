using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Scanlink.Web;

public partial class ReportDialog : ComponentBase
{
    private const long MaxLogoBytes = 1_500_000;

    private enum ReportStep
    {
        Setup,
        Patient,
        Doctor,
        Protocol,
        Preview,
    }

    private ReportStep step = ReportStep.Setup;
    private string? logoError;
    private string? pdfError;
    private IJSObjectReference? module;
    private ReportDraft? seenDraft;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Parameter]
    public bool Open { get; set; }

    [Parameter]
    public ReportDraft Draft { get; set; } = default!;

    [Parameter]
    public DateTime ExamStart { get; set; }

    [Parameter]
    public double DurationSeconds { get; set; }

    [Parameter]
    public IReadOnlyList<ProtocolProbe> Probes { get; set; } = [];

    [Parameter]
    public EventCallback OnClose { get; set; }

    private string Title => step switch
    {
        ReportStep.Patient => "Данные пациента",
        ReportStep.Doctor => "Данные врача и медицинского учреждения",
        ReportStep.Protocol => Draft.Catalog.Title,
        ReportStep.Preview => "Протокол ЭЭГ-обследования",
        _ => "Параметры протокола",
    };

    private string? StepLabel
    {
        get
        {
            var path = Path.ToList();
            var index = path.IndexOf(step);
            return index < 0 ? null : $"{index + 1}/{path.Count}";
        }
    }

    private IEnumerable<ReportStep> Path
    {
        get
        {
            if (Draft.IncludePatient)
                yield return ReportStep.Patient;
            if (Draft.IncludeDoctor)
                yield return ReportStep.Doctor;
            yield return ReportStep.Protocol;
        }
    }

    private string ExamLine
    {
        get
        {
            var clock = TimeSpan.FromSeconds(Math.Max(0, Math.Round(DurationSeconds)));
            var duration = $"{(int)clock.TotalHours:00}:{clock.Minutes:00}:{clock.Seconds:00}";
            var place = string.IsNullOrWhiteSpace(Draft.Institution) ? "" : "  " + Draft.Institution.Trim();
            return $"Дата обследования {ExamStart:dd.MM.yyyy HH:mm:ss}   Длительность {duration}{place}";
        }
    }

    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(seenDraft, Draft))
        {
            seenDraft = Draft;
            step = ReportStep.Setup;
            logoError = null;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
            module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js?v=10");
    }

    private void Start() => step = Path.First();

    private void Next()
    {
        var path = Path.ToList();
        var index = path.IndexOf(step);
        step = index < 0 || index + 1 >= path.Count ? ReportStep.Preview : path[index + 1];
    }

    private void Back()
    {
        if (step == ReportStep.Preview)
        {
            step = ReportStep.Protocol;
            return;
        }

        var path = Path.ToList();
        var index = path.IndexOf(step);
        step = index <= 0 ? ReportStep.Setup : path[index - 1];
    }

    private void FormProtocol() => step = ReportStep.Preview;

    private async Task PrintProtocol()
    {
        if (module is not null)
            await module.InvokeVoidAsync("printProtocol");
    }

    private async Task DownloadPdf()
    {
        pdfError = null;
        try
        {
            var bytes = ProtocolPdf.Create(Draft, ExamLine, Probes);
            if (module is null)
            {
                pdfError = "PDF не собрался.";
                return;
            }

            await module.InvokeVoidAsync("downloadFile", "Протокол ЭЭГ.pdf", bytes);
        }
        catch (Exception)
        {
            pdfError = "PDF не собрался.";
        }
    }

    private async Task Close() => await OnClose.InvokeAsync();

    private void DecreaseAge() => Draft.Age = Math.Max(0, Draft.Age - 1);

    private void IncreaseAge() => Draft.Age = Math.Min(120, Draft.Age + 1);

    private void DecreaseMonths() => Draft.AgeMonths = Math.Max(0, Draft.AgeMonths - 1);

    private void IncreaseMonths() => Draft.AgeMonths = Math.Min(11, Draft.AgeMonths + 1);

    private void Refresh()
    {
    }

    private void Pick(string key, string text)
    {
        Draft.Answers[key] = text;
        Draft.SavedName = null;
    }

    private async Task LoadLogo(InputFileChangeEventArgs args)
    {
        logoError = null;
        var file = args.File;
        if (file.Size > MaxLogoBytes)
        {
            logoError = "Логотип больше 1,5 МБ.";
            return;
        }

        await using var stream = file.OpenReadStream(MaxLogoBytes);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var type = string.IsNullOrWhiteSpace(file.ContentType) ? "image/png" : file.ContentType;
        Draft.LogoDataUrl = $"data:{type};base64,{Convert.ToBase64String(buffer.ToArray())}";
    }

    private static string Show(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();
}
