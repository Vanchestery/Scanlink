using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;
using Scanlink.Signal;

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
    private string surname = "";
    private string given = "";
    private string patronymic = "";
    private string seenName = "";
    private string doctorSurname = "";
    private string doctorGiven = "";
    private string doctorPatronymic = "";
    private string seenDoctor = "";
    private bool openSeen;
    private bool profileReady;
    private Task? deskLoad;
    private bool savingProtocol;
    private bool askDownload;
    private bool protocolStored;
    private byte[]? readyPdf;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Inject]
    private DoorClient Door { get; set; } = default!;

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
    public IReadOnlyList<ProbeRhythm> Rhythm { get; set; } = [];

    [Parameter]
    public EventCallback OnClose { get; set; }

    [Parameter]
    public string? StudyId { get; set; }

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

    private string Surname
    {
        get => surname;
        set
        {
            surname = value;
            WriteName();
        }
    }

    private string Given
    {
        get => given;
        set
        {
            given = value;
            WriteName();
        }
    }

    private string Patronymic
    {
        get => patronymic;
        set
        {
            patronymic = value;
            WriteName();
        }
    }

    private string DoctorSurname
    {
        get => doctorSurname;
        set
        {
            doctorSurname = value;
            WriteDoctor();
        }
    }

    private string DoctorGiven
    {
        get => doctorGiven;
        set
        {
            doctorGiven = value;
            WriteDoctor();
        }
    }

    private string DoctorPatronymic
    {
        get => doctorPatronymic;
        set
        {
            doctorPatronymic = value;
            WriteDoctor();
        }
    }

    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(seenDraft, Draft))
        {
            seenDraft = Draft;
            step = ReportStep.Setup;
            logoError = null;
            openSeen = false;
            profileReady = false;
            deskLoad = null;
            ReadName();
            ReadDoctor();
        }

        if (!string.Equals(seenName, Draft.PatientName, StringComparison.Ordinal))
            ReadName();
        if (!string.Equals(seenDoctor, Draft.DoctorName, StringComparison.Ordinal))
            ReadDoctor();
        if (Open && !openSeen)
        {
            openSeen = true;
            profileReady = false;
            deskLoad = LoadDesk();
        }
        else if (!Open)
        {
            openSeen = false;
        }
    }

    private bool DoctorBlank() =>
        string.IsNullOrWhiteSpace(Draft.DoctorName)
        && string.IsNullOrWhiteSpace(Draft.Institution)
        && string.IsNullOrWhiteSpace(Draft.LogoDataUrl);

    private async Task LoadDesk()
    {
        var emptyAtStart = DoctorBlank();
        var desk = await Door.LoadDesk();
        if (desk is null)
            return;
        if (emptyAtStart && string.IsNullOrWhiteSpace(Draft.DoctorName))
        {
            Draft.DoctorName = desk.Name ?? "";
            ReadDoctor();
        }

        if (emptyAtStart && string.IsNullOrWhiteSpace(Draft.Institution))
            Draft.Institution = desk.Institution ?? "";
        if (emptyAtStart && string.IsNullOrWhiteSpace(Draft.LogoDataUrl) && !string.IsNullOrWhiteSpace(desk.LogoDataUrl))
            Draft.LogoDataUrl = desk.LogoDataUrl;
        profileReady = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task RememberDoctor()
    {
        if (step != ReportStep.Doctor)
            return;
        if (deskLoad is not null)
            await deskLoad;
        if (!profileReady)
            return;
        WriteDoctor();
        await Door.SaveDoctorProfile(Draft.DoctorName ?? "", Draft.Institution ?? "", Draft.LogoDataUrl);
    }

    private void ReadName()
    {
        (surname, given, patronymic) = PatientPassport.Split(Draft.PatientName);
        seenName = Draft.PatientName ?? "";
    }

    private void WriteName()
    {
        var full = PatientPassport.Join(surname, given, patronymic);
        Draft.PatientName = full;
        seenName = full;
    }

    private void ReadDoctor()
    {
        (doctorSurname, doctorGiven, doctorPatronymic) = PatientPassport.Split(Draft.DoctorName);
        seenDoctor = Draft.DoctorName ?? "";
    }

    private void WriteDoctor()
    {
        var full = PatientPassport.Join(doctorSurname, doctorGiven, doctorPatronymic);
        Draft.DoctorName = full;
        seenDoctor = full;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
            module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js?v=27");
    }

    private void Start() => step = Path.First();

    private async Task Next()
    {
        if (step == ReportStep.Patient)
            WriteName();
        await RememberDoctor();
        var path = Path.ToList();
        var index = path.IndexOf(step);
        step = index < 0 || index + 1 >= path.Count ? ReportStep.Preview : path[index + 1];
    }

    private async Task Back()
    {
        if (step == ReportStep.Preview)
        {
            step = ReportStep.Protocol;
            return;
        }

        await RememberDoctor();
        var path = Path.ToList();
        var index = path.IndexOf(step);
        step = index <= 0 ? ReportStep.Setup : path[index - 1];
    }

    private async Task FormProtocol()
    {
        if (savingProtocol)
            return;
        savingProtocol = true;
        pdfError = null;
        try
        {
            var bytes = await ProtocolFile();
            if (bytes is null)
                return;
            if (!string.IsNullOrEmpty(StudyId) && !await Door.SaveProtocol(StudyId, bytes))
            {
                pdfError = "Протокол не сохранился в запросе.";
                return;
            }

            readyPdf = bytes;
            protocolStored = !string.IsNullOrEmpty(StudyId);
            askDownload = true;
            step = ReportStep.Preview;
        }
        finally
        {
            savingProtocol = false;
        }
    }

    private string PaperName => ProtocolNames.File(Surname, ExamStart == default ? null : ExamStart);

    private async Task AnswerDownload(bool download)
    {
        askDownload = false;
        if (!download || readyPdf is null || module is null)
            return;
        await module.InvokeVoidAsync("downloadFile", PaperName, readyPdf);
    }

    private async Task PrintProtocol()
    {
        var bytes = await ProtocolFile();
        if (bytes is null || module is null)
            return;

        await module.InvokeVoidAsync("printPdf", bytes);
    }

    private async Task DownloadPdf()
    {
        var bytes = await ProtocolFile();
        if (bytes is null || module is null)
            return;

        await module.InvokeVoidAsync("downloadFile", PaperName, bytes);
    }

    private async Task<byte[]?> ProtocolFile()
    {
        pdfError = null;
        try
        {
            var sheets = await ProtocolShots();
            if (sheets is null)
            {
                pdfError = "PDF не собрался.";
                return null;
            }

            var bytes = ProtocolPdf.Create(Draft, ExamLine, Probes, Rhythm, sheets);
            if (module is null)
                pdfError = "PDF не собрался.";
            return bytes;
        }
        catch (Exception)
        {
            pdfError = "PDF не собрался.";
            return null;
        }
    }

    private async Task<IReadOnlyList<byte[]>?> ProtocolShots()
    {
        if (string.IsNullOrEmpty(StudyId))
            return [];
        var ids = await Door.ListShots(StudyId);
        if (ids is null)
            return null;
        var sheets = new List<byte[]>(ids.Length);
        foreach (var id in ids)
        {
            var file = await Door.ReadShot(StudyId, id);
            if (file is null)
                return null;
            sheets.Add(file);
        }

        return sheets;
    }

    private async Task Close()
    {
        await RememberDoctor();
        await OnClose.InvokeAsync();
    }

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
