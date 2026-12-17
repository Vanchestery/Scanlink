using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Scanlink.Edf;
using Scanlink.Signal;

namespace Scanlink.Web;

public partial class Viewer : ComponentBase
{
    private const double PixelsPerMillimetre = 96d / 25.4d;
    private const long MaxBytes = 256L * 1024 * 1024;

    private static readonly double[] Sensitivities = [1, 2, 3, 5, 7, 10, 15, 20, 30, 50, 70, 100, 150, 200];
    private static readonly double[] Speeds = [5, 7.5, 15, 30, 60, 120];
    private static readonly double[] HighPassOptions = [0.16, 0.3, 0.5, 0.7, 1, 1.6, 2, 5, 10];
    private static readonly double[] LowPassOptions = [15, 30, 35, 40, 50, 60, 70, 100];
    private static readonly double[] NotchOptions = [50, 60];
    private static readonly double[] CaliperChoices = [5, 10, 20, 50, 100, 200, 500, 1000];

    private readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private readonly CultureInfo russian = CultureInfo.GetCultureInfo("ru-RU");
    private readonly Dictionary<string, double> polyUnits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> polySwing = new(StringComparer.Ordinal);

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    [Inject]
    private DoorClient Door { get; set; } = default!;

    [Parameter]
    public string? StudyId { get; set; }

    [Parameter]
    public int StudyToken { get; set; }

    [Parameter]
    public EventCallback OnLeaveStudy { get; set; }

    private int seenStudyToken = -1;
    private int loadGeneration;
    private string conclusion = "";
    private string conclusionDraft = "";
    private string? conclusionMessage;
    private bool conclusionOpen;
    private bool conclusionBusy;
    private string studyClientName = "";
    private string studySenderName = "";
    private string studySex = "";
    private int? studyAgeYears;
    private int? studyAgeMonths;
    private string studyDiagnosis = "";
    private string studyNote = "";
    private DateTimeOffset? studyRequestedAt;
    private int? studyMinutes;
    private int? studyListRubles;
    private int? studyAgreedRubles;
    private int? studyWaitMinutes;
    private bool infoOpen;

    private IJSObjectReference? module;
    private InputFile? filePicker;
    private DotNetObjectReference<Viewer>? resizeRef;
    private ElementReference stage;
    private ElementReference paper;
    private ElementReference canvas;
    private ElementReference timebar;
    private ElementReference rulerCanvas;
    private ElementReference studyScale;
    private ElementReference aeegPaper;
    private ElementReference aeegCanvas;
    private const int AeegBandPx = 108;
    private ElementReference videoPanel;
    private bool videoOpen;
    private bool videoAsk;
    private bool videoCanAsk;
    private int? videoMode;
    private int videoGeneration;
    private double? videoSeconds;
    private string videoNote = "";
    private string videoAskText = "";
    private string? studyVideoUrl;
    private string? studyVideoShown;
    private const int AlignStart = 0;
    private const int AlignEnd = 1;
    private const int AlignMiddle = 2;
    private bool playing;
    private int slideGeneration;
    private bool slideBusy;
    private bool aeegOn;
    private bool aeegBusy;
    private int aeegTicket;
    private List<AeegSeries>? aeegSeries;
    private int aeegVersion;
    private bool aeegPinned;
    private bool aeegHover;
    private int aeegHoverTicket;
    private string? aeegNote;
    private int aeegNoteTicket;
    private string aeegPainted = "";
    private bool aeegPaintPending;

    private bool AeegReady => aeegOn && aeegSeries is { Count: > 0 };

    private bool AeegVisible => aeegPinned || aeegHover;
    private int playGeneration;
    private DotNetObjectReference<Viewer>? glideRef;
    private int stripWant;
    private int glideDirection = 1;
    private string? watchedPaperId;
    private EdfRecording? recording;
    private IDisposable? held;
    private bool windowed;
    private SampleWindow? pane;
    private int cacheEpoch;
    private WaveChunk?[] chunks = [];
    private bool cachePumping;
    private string? fileName;
    private string? error;
    private bool loading;
    private string loadingCaption = "Читаю файл…";
    private const string BreakNote = "Файл прерывистый: между блоками бывают разрывы. Черта на временной шкале показывает место разрыва.";
    private string? breakNote;
    private double[] breakTimes = [];
    private double[] recordOnsets = [];
    private bool redrawQueued;
    private bool scaleQueued;
    private double stripOrigin = -1;
    private double stripSpan;
    private bool stripLock;
    private int stripTicket;
    private bool rulerOn;
    private bool amplitudeOn;
    private bool rulerDrag;
    private bool labelOn;
    private bool labelDrag;
    private bool labelMenu;
    private bool placeLabelMenu;
    private bool labelMenuPlaced;
    private double labelMenuX;
    private double labelMenuY;
    private double labelMenuMax = 480;
    private double menuFrameX;
    private double menuFrameY;
    private double menuFrameW;
    private double menuFrameH;
    private ElementReference labelMenuPop;
    private int shotListEpoch;
    private double? pendingStart;
    private double? pendingEnd;
    private int pendingNote = -1;
    private string? waveTip;
    private double waveTipX;
    private double waveTipY;
    private double hoverX = -1;
    private double hoverY = -1;
    private bool printOpen;
    private bool printPreparing;
    private string? printPrep;
    private const string PrintPrepNote = "Подготовка печати";
    private bool shotsOpen;
    private readonly List<string> shotIds = [];
    private int shotIndex;
    private string? shotUrl;
    private const string ShotSavingNote = "Сохраняется снимок";
    private const string ShotSavedNote = "Снимок сохранён";

    private string? shotNote;
    private bool shotBusy;
    private bool shotSaving;
    private int shotNoteToken;
    private string printScope = "screen";
    private int printProbe;
    private string printFromText = "0:00";
    private string printToText = "0:10";
    private bool printLandscape = true;
    private string? printError;
    private readonly List<TapeNote> notes = [];
    private bool reportOpen;
    private bool reportPreparing;
    private readonly HashSet<string> hiddenChannels = [];
    private string montage = Montage.Monopolar;
    private ReportDraft reportDraft = new();
    private int paperWidth = 800;
    private int stageHeight;
    private double pitchPx = ChannelPitch.Comfortable;
    private double viewStart;
    private const string PolyInk = "#c62828";
    private double uvPerMm = 7;
    private double mmPerSec = 30;
    private double? highPass = 0.7;
    private double? lowPass = 60;
    private double? notchHz = 50;
    private double? panOriginX;
    private double panOriginStart;
    private double? markStart;
    private double? markEnd;
    private int markChannel;
    private string? markText;
    private double markTopPx;
    private double markBottomPx;
    private int crossChannel = -1;
    private double? crossLeft;
    private double? crossRight;
    private bool crossShown;
    private long breathedAt;

    private bool NoWaves => recording is null || !Waves.Any();

    private bool ShowPaper => !loading && Shown.Any();

    private bool AllShown => Leads.Count > 0 && hiddenChannels.Count == 0;

    private bool notchSkipped
    {
        get
        {
            if (notchHz is not double hz)
                return false;

            var eeg = false;
            foreach (var lead in Leads)
            {
                if (IsPoly(lead))
                    continue;
                eeg = true;
                if (hz < lead.SampleRateHz * 0.45)
                    return false;
            }

            return eeg;
        }
    }

    private string NotchNote => notchSkipped
        ? $"Режектор {notchHz?.ToString("0.##", russian)} Гц пропущен: для этой частоты дискретизации он попал бы на край спектра."
        : "";

    private readonly HashSet<string> toastClosed = [];
    private readonly Dictionary<string, string> toastArmed = [];
    private readonly Dictionary<string, int> toastToken = [];
    private int toastSerial;

    private bool ShowToast(string key, string? text) =>
        !string.IsNullOrEmpty(text) && !toastClosed.Contains(key + "\n" + text);

    private void CloseToast(string key, string? text)
    {
        if (!string.IsNullOrEmpty(text))
            toastClosed.Add(key + "\n" + text);
    }

    private void NoteToasts()
    {
        NoteToast("montage", MontageNote);
        NoteToast("notch", NotchNote);
        NoteToast("error", error);
        NoteToast("print", printOpen ? null : printError);
        if (shotNote is ShotSavingNote or ShotSavedNote)
            return;
        NoteToast("shot", shotNote);
    }

    private void NoteToast(string key, string? text)
    {
        if (string.IsNullOrEmpty(text) || !ShowToast(key, text))
        {
            toastArmed.Remove(key);
            return;
        }

        if (toastArmed.TryGetValue(key, out var armed) && armed == text)
            return;
        toastArmed[key] = text;
        var token = ++toastSerial;
        toastToken[key] = token;
        _ = RetireToast(key, text, token);
    }

    private async Task RetireToast(string key, string text, int token)
    {
        await Task.Delay(TimeSpan.FromSeconds(30));
        if (!toastToken.TryGetValue(key, out var current) || current != token)
            return;
        CloseToast(key, text);
        if (key == "error" && error == text)
            error = null;
        if (key == "print" && printError == text)
            printError = null;
        if (key == "shot" && shotNote == text)
            shotNote = null;
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private string ShotPreview(string shotId) =>
        "api/studies/" + Uri.EscapeDataString(StudyId ?? "") + "/shots/" + Uri.EscapeDataString(shotId) + "#toolbar=0&navpanes=0&scrollbar=0&view=Fit";

    private IEnumerable<EdfSignal> Waves =>
        recording?.Signals.Where(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0) ?? [];

    private IReadOnlyList<TraceLead> Leads
    {
        get
        {
            if (recording is null)
                return [];

            return Montage.Arrange(
                    montage,
                    Waves.Select(signal => new NamedChannel(signal.Index, signal.Label, signal.SampleRateHz!.Value)).ToArray())
                .Select(pair => new TraceLead(
                    pair.Grid2 < 0 ? "s" + pair.Grid1 : pair.Label,
                    pair.Label,
                    pair.SampleRateHz,
                    pair.Grid1,
                    pair.Grid2))
                .ToArray();
        }
    }

    private IEnumerable<TraceLead> PolyLeads => Shown.Where(IsPoly);

    private IEnumerable<TraceLead> Shown => Leads.Where(lead => !hiddenChannels.Contains(lead.Key));

    private string MontageNote
    {
        get
        {
            var scheme = Montage.Pairs(montage);
            var eeg = Leads.Count(lead => !IsPoly(lead));
            if (scheme.Count == 0 || eeg == scheme.Count)
                return "";
            return $"В файле нашлись {eeg} из {scheme.Count} пар. Остальные электроды в записи не названы.";
        }
    }

    private double VisibleSeconds =>
        paperWidth < 40 ? 10 : paperWidth / PixelsPerMillimetre / mmPerSec;

    private double PixelsPerSecond => PixelsPerMillimetre * mmPerSec;

    private double MaxStart =>
        recording is null ? 0 : Math.Max(0, recording.RecordedSpanSeconds - VisibleSeconds);

    private double CaliperUv
    {
        get
        {
            var target = 48d / PixelsPerMillimetre * uvPerMm;
            var best = CaliperChoices[0];
            foreach (var choice in CaliperChoices)
            {
                if (Math.Abs(Math.Log(choice) - Math.Log(target)) < Math.Abs(Math.Log(best) - Math.Log(target)))
                    best = choice;
            }

            return best;
        }
    }

    private double CaliperPx => CaliperUv / uvPerMm * PixelsPerMillimetre;

    private string CaliperStyle => $"height:{CaliperPx.ToString("0.0", invariant)}px";

    private string CaliperText => CaliperUv.ToString("0", invariant) + " мкВ";

    private int RowPx => Math.Max(1, (int)Math.Round(pitchPx));

    private string LabelStyle =>
        $"height:{RowPx.ToString(invariant)}px;font-size:{(RowPx >= 20 ? 13 : RowPx >= 14 ? 11 : 9).ToString(invariant)}px";

    private double SheetSeconds => TracePdf.PageSeconds(printLandscape, mmPerSec) * 0.998;

    private string TapeFacts
    {
        get
        {
            if (recording is null)
                return "";
            var channels = recording.Signals.Count(signal => !signal.IsAnnotation);
            var rates = recording.Signals
                .Where(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0)
                .Select(signal => signal.SampleRateHz!.Value)
                .Distinct()
                .ToArray();
            var rate = rates.Length switch
            {
                0 => "",
                1 => " · " + rates[0].ToString("0.##", russian) + " Гц",
                _ => " · разные Гц",
            };
            return FormatClock(recording.RecordedSpanSeconds) + " · " + channels + " кан." + rate;
        }
    }

    private string WindowLabel =>
        recording is null
            ? ""
            : $"{FormatClock(viewStart)} – {FormatClock(viewStart + VisibleSeconds)} / {FormatClock(recording.RecordedSpanSeconds)}";

    private string AeegWindowStyle
    {
        get
        {
            if (recording is null || recording.RecordedSpanSeconds <= 0)
                return "display:none";
            var span = recording.RecordedSpanSeconds;
            var left = viewStart / span * 100;
            var width = VisibleSeconds / span * 100;
            return $"left:{left.ToString("0.####", invariant)}%;width:{width.ToString("0.####", invariant)}%";
        }
    }

    private IReadOnlyList<EdfSignal> AeegSignals =>
        Waves
            .Where(signal => !PolyLead.IsNamed(signal.Label) && AmplitudeIntegrated.BandFits(signal.SampleRateHz!.Value))
            .Where(signal => !hiddenChannels.Contains("s" + signal.Index))
            .ToArray();

    private string PrintSummary
    {
        get
        {
            var high = highPass is null ? "выкл" : highPass.Value.ToString("0.##", russian) + " Гц";
            var low = lowPass is null ? "выкл" : lowPass.Value.ToString("0.##", russian) + " Гц";
            var notchText = notchHz is null ? "выкл" : notchHz.Value.ToString("0.##", russian) + " Гц";
            var scheme = montage switch
            {
                Montage.Longitudinal => "продольный",
                Montage.Transverse => "поперечный",
                _ => "монополяр",
            };
            return $"{fileName} · {WindowLabel} · {scheme} · {uvPerMm.ToString("0.##", russian)} мкВ/мм · {mmPerSec.ToString("0.##", russian)} мм/с · ФВЧ {high} · ФНЧ {low} · режектор {notchText}";
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        NoteToasts();

        if (firstRender)
        {
            module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js?v=41");
            resizeRef = DotNetObjectReference.Create(this);
            glideRef = DotNetObjectReference.Create(this);
            await module.InvokeVoidAsync("bindVideo", videoPanel, resizeRef);
            await module.InvokeVoidAsync("bindGlide", glideRef);
            await ApplyStudyVideo();
        }

        if (placeLabelMenu && labelMenu && module is not null && !string.IsNullOrEmpty(canvas.Id) && !string.IsNullOrEmpty(labelMenuPop.Id))
        {
            placeLabelMenu = false;
            try
            {
                var placed = await module.InvokeAsync<LabelSpot>(
                    "placeLabelMenu",
                    labelMenuPop,
                    canvas,
                    new { x = menuFrameX, y = menuFrameY, width = menuFrameW, height = menuFrameH },
                    string.IsNullOrEmpty(timebar.Id) ? null : timebar);
                labelMenuX = placed.Left;
                labelMenuY = placed.Top;
                labelMenuMax = Math.Max(120, placed.MaxHeight);
            }
            catch (JSException)
            {
                labelMenuX = 8;
                labelMenuY = 8;
            }

            labelMenuPlaced = true;
            StateHasChanged();
        }

        if (module is null || resizeRef is null || string.IsNullOrEmpty(paper.Id))
            return;

        if (watchedPaperId != paper.Id)
        {
            watchedPaperId = paper.Id;
            await module.InvokeVoidAsync("watch", string.IsNullOrEmpty(stage.Id) ? paper : stage, resizeRef);
        }
        if (aeegPaintPending && !redrawQueued)
        {
            aeegPaintPending = false;
            await PaintAeeg();
        }
        if (scaleQueued && !string.IsNullOrEmpty(studyScale.Id))
        {
            scaleQueued = false;
            try
            {
                await PaintScale();
            }
            catch (JSException)
            {
            }
        }
        if (!redrawQueued)
            return;

        redrawQueued = false;
        await MeasureAndDraw();
    }

    protected override async Task OnParametersSetAsync()
    {
        if (string.IsNullOrEmpty(StudyId) || StudyToken == seenStudyToken)
            return;
        seenStudyToken = StudyToken;
        await LoadStudy(StudyId);
    }

    private async Task LoadStudy(string id)
    {
        var generation = ++loadGeneration;
        loading = true;
        loadingCaption = "Читаю файл…";
        error = null;
        conclusionOpen = false;
        conclusionMessage = null;
        infoOpen = false;
        await InvokeAsync(StateHasChanged);
        MemoryStream? preface = null;
        try
        {
            var prefaceTask = Door.StudyPreface(id);
            var listTask = Door.Studies();
            var marksTask = Door.StudyMarks(id);
            var bytes = await prefaceTask;
            var list = await listTask;
            if (generation != loadGeneration)
                return;
            if (bytes is null)
            {
                error = "Файл запроса не открылся.";
                return;
            }

            var card = list.FirstOrDefault(item => item.Id == id);
            conclusion = card?.Conclusion ?? "";
            studyClientName = card?.ClientName ?? "";
            studySenderName = card?.SenderName ?? "";
            studySex = card?.Sex ?? "";
            studyAgeYears = card?.AgeYears;
            studyAgeMonths = card?.AgeMonths;
            studyDiagnosis = card?.Diagnosis ?? "";
            studyNote = card?.Note ?? "";
            studyRequestedAt = card is null ? null : card.RequestedAt;
            studyMinutes = card?.Minutes;
            studyListRubles = card?.ListRubles;
            studyAgreedRubles = card?.AgreedRubles;
            studyWaitMinutes = card?.WaitMinutes;
            preface = new MemoryStream(bytes, writable: false);
            var opened = EdfReader.Open(preface);
            var owned = preface;
            preface = null;
            if (opened.Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
            {
                loadingCaption = "Собираю время блоков…";
                await InvokeAsync(StateHasChanged);
                var onsets = await Door.StudyOnsets(id);
                if (generation != loadGeneration)
                {
                    opened.Dispose();
                    owned.Dispose();
                    return;
                }

                if (onsets is null || onsets.Length != opened.DataRecordCount)
                {
                    opened.Dispose();
                    owned.Dispose();
                    throw new IOException("Время блоков прерывистой записи не собралось.");
                }

                opened.InstallOnsets(onsets);
            }

            Swap(opened, owned, card?.FileName ?? "запрос.edf", remoteWindow: true);
            studyVideoUrl = card?.VideoReady == true ? $"api/studies/{Uri.EscapeDataString(id)}/video" : null;
            await ApplyStudyVideo();
            _ = ApplyMarksLater(marksTask, generation);
        }
        catch (Exception exception)
        {
            preface?.Dispose();
            if (generation == loadGeneration)
                error = exception.Message;
        }
        finally
        {
            if (generation == loadGeneration)
            {
                loading = false;
                redrawQueued = recording is not null;
                if (recording is not null)
                    _ = RefreshShotCount();
            }
        }
    }

    private async Task OpenInfo()
    {
        await StopPlayback();
        infoOpen = true;
    }

    private void CloseInfo() => infoOpen = false;

    private List<(string Label, string Value)> PatientRows()
    {
        var rows = new List<(string Label, string Value)>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                rows.Add((label, value.Trim()));
        }

        Add("ФИО", studyClientName);
        Add("Пол", studySex);
        if (studyAgeYears is int years)
            Add("Возраст", PatientPassport.Phrase(years, years < 2 ? studyAgeMonths ?? 0 : 0));
        Add("Предварительный диагноз", studyDiagnosis);
        Add("Отправитель", studySenderName);
        if (studyRequestedAt is DateTimeOffset sent)
            Add("Прислано", sent.LocalDateTime.ToString("dd.MM.yyyy HH:mm"));
        Add("Примечание", studyNote);
        if (studyMinutes is int minutes)
            Add("Длительность в заявке", minutes + " мин");
        if (studyListRubles is int list)
            Add("Цена по прайсу", list + " ₽");
        if (studyAgreedRubles is int agreed)
            Add("Согласованная цена", agreed + " ₽");
        if (studyWaitMinutes is int wait)
            Add("Ожидание", wait % 60 == 0 ? wait / 60 + " ч" : wait + " мин");
        if (!string.IsNullOrEmpty(StudyId))
            Add("Заключение", string.IsNullOrWhiteSpace(conclusion) ? "ещё нет" : "записано");
        return rows;
    }

    private List<(string Label, string Value)> FileRows()
    {
        var rows = new List<(string Label, string Value)>();
        if (recording is null)
            return rows;
        rows.Add(("Файл", string.IsNullOrWhiteSpace(fileName) ? "—" : fileName));
        rows.Add(("Формат", KindName(recording.Kind)));
        rows.Add(("Начало", recording.Start.ToString("dd.MM.yyyy HH:mm:ss")));
        rows.Add(("Длительность", FormatFullClock(recording.RecordedSpanSeconds)));
        rows.Add(("Блоков", recording.DataRecordCount.ToString(russian)));
        rows.Add(("Длина блока", recording.RecordDurationSeconds.ToString("0.###", russian) + " с"));
        rows.Add(("Байт на отсчёт", recording.BytesPerSample.ToString(russian)));
        rows.Add(("Каналов с кривой", recording.Signals.Count(signal => !signal.IsAnnotation).ToString(russian)));
        var marks = recording.Signals.Count(signal => signal.IsAnnotation);
        if (marks > 0)
            rows.Add(("Каналов с отметками", marks.ToString(russian)));
        if (!string.IsNullOrWhiteSpace(recording.RecordingId))
            rows.Add(("Идентификатор записи", recording.RecordingId.Trim()));
        if (!string.IsNullOrWhiteSpace(recording.Patient))
            rows.Add(("Пациент в заголовке файла", recording.Patient.Trim()));
        if (recording.Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
            rows.Add(("Ход записи", "между блоками бывают разрывы"));
        return rows;
    }

    private static string KindName(EdfFileKind kind) => kind switch
    {
        EdfFileKind.ClassicEdf => "EDF",
        EdfFileKind.EdfPlusC => "EDF+C",
        EdfFileKind.EdfPlusD => "EDF+D",
        EdfFileKind.Bdf => "BDF",
        EdfFileKind.BdfPlusC => "BDF+C",
        EdfFileKind.BdfPlusD => "BDF+D",
        _ => kind.ToString(),
    };

    private static string ShowCell(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();

    private string SignalRange(EdfSignal signal) =>
        signal.PhysicalMin.ToString("0.##", russian) + "… " + signal.PhysicalMax.ToString("0.##", russian);

    private async Task OpenConclusion()
    {
        await StopPlayback();
        conclusionDraft = conclusion;
        conclusionMessage = null;
        conclusionOpen = true;
    }

    private void CloseConclusion()
    {
        conclusionOpen = false;
        conclusionMessage = null;
    }

    private async Task WriteConclusion()
    {
        var text = conclusionDraft.Trim();
        if (text.Length > 4000)
        {
            conclusionMessage = "Заключение длиннее 4000 знаков.";
            return;
        }

        conclusion = text;
        reportDraft.Conclusion = text;
        if (string.IsNullOrEmpty(StudyId) || text.Length == 0)
        {
            conclusionOpen = false;
            conclusionMessage = null;
            return;
        }

        conclusionBusy = true;
        conclusionMessage = null;
        var fault = await Door.SendConclusion(StudyId, text);
        conclusionBusy = false;
        if (fault is null || fault == "closed")
        {
            conclusionOpen = false;
            return;
        }

        conclusionMessage = fault switch
        {
            "text" => "Напишите заключение.",
            "price" => "Сначала запишите цену в запросах: длина вне прайса.",
            "offline" => "Нет связи с дверью.",
            _ => "Заключение не отправилось.",
        };
    }

    private async Task ShowVideo()
    {
        videoOpen = true;
        if (module is not null)
            await module.InvokeVoidAsync("seekVideo", Clamp(viewStart));
    }

    private void HideVideo() => videoOpen = false;

    private async Task ApplyStudyVideo()
    {
        if (module is null)
            return;
        if (studyVideoUrl is not null)
        {
            if (studyVideoUrl == studyVideoShown)
                return;
            studyVideoShown = studyVideoUrl;
            await module.InvokeVoidAsync("openVideoUrl", studyVideoUrl);
        }
        else
        {
            if (studyVideoShown is not null)
            {
                studyVideoShown = null;
                videoSeconds = null;
                await module.InvokeVoidAsync("forgetVideo");
            }

            if (videoSeconds is null)
                videoOpen = false;
        }
    }

    [JSInvokable]
    public void OnVideoCleared(int generation)
    {
        videoGeneration = generation;
        videoSeconds = null;
        videoAsk = false;
        videoCanAsk = false;
        videoMode = null;
        videoNote = "";
        videoAskText = "";
        _ = InvokeAsync(StateHasChanged);
    }

    [JSInvokable]
    public async Task OnVideoLength(int generation, double seconds)
    {
        if (generation != videoGeneration || recording is null)
            return;
        if (!double.IsFinite(seconds) || seconds <= 0)
            return;
        if (videoSeconds is not null && Math.Abs(videoSeconds.Value - seconds) < 0.05)
            return;

        var previous = videoSeconds;
        var chosen = videoMode;
        videoSeconds = seconds;
        if (previous is not null && chosen is not null && Math.Abs(previous.Value - seconds) < 1)
        {
            await ApplyChosen(chosen.Value);
            return;
        }

        await ApplyLength();
    }

    private async Task ReopenVideoAsk()
    {
        if (!videoCanAsk || string.IsNullOrEmpty(videoAskText))
            return;
        if (playing)
            await StopPlayback();
        videoAsk = true;
    }

    private Task AlignVideo(int mode) => ApplyChosen(mode);

    private async Task ApplyLength()
    {
        if (recording is null || videoSeconds is null || module is null)
            return;

        var diff = recording.RecordedSpanSeconds - videoSeconds.Value;
        if (Math.Abs(diff) < 1)
        {
            videoCanAsk = false;
            await ApplyChosen(AlignEnd);
            return;
        }

        if (playing)
            await StopPlayback();
        videoMode = null;
        videoCanAsk = true;
        videoAsk = true;
        var gap = Math.Abs(diff).ToString("0.#", russian);
        var which = diff > 0 ? "короче" : "длиннее";
        videoAskText = $"Расхождение в таймингах {gap} с. Ролик {which} сигнала. Как выровнять видео?";
        videoNote = $"расхождение {gap} с";
        await module.InvokeVoidAsync("clearVideoLag");
        await InvokeAsync(StateHasChanged);
    }

    private async Task ApplyChosen(int mode)
    {
        if (recording is null || videoSeconds is null || module is null)
            return;

        videoAsk = false;
        videoMode = mode;
        videoNote = AlignLabel(mode);
        var lag = VideoLag(mode, recording.RecordedSpanSeconds, videoSeconds.Value);
        await module.InvokeVoidAsync("setVideoLag", lag, videoNote);
        await module.InvokeVoidAsync("seekVideo", Clamp(viewStart));
        if (playing)
            await module.InvokeVoidAsync("playVideo");
        await InvokeAsync(StateHasChanged);
    }

    private static string AlignLabel(int mode) => mode switch
    {
        AlignStart => "С начала",
        AlignMiddle => "По середине",
        _ => "С конца",
    };

    private static double VideoLag(int mode, double eegSeconds, double pictureSeconds)
    {
        var gap = eegSeconds - pictureSeconds;
        return mode switch
        {
            AlignStart => 0,
            AlignMiddle => gap / 2,
            _ => gap,
        };
    }

    private async Task RealignAfterSwap()
    {
        try
        {
            if (module is not null)
                await module.InvokeVoidAsync("pauseVideo");
            await ApplyLength();
        }
        catch (JSException)
        {
        }
        catch (JSDisconnectedException)
        {
        }
    }

    [JSInvokable]
    public async Task OnCanvasResized()
    {
        if (module is null || string.IsNullOrEmpty(paper.Id))
            return;

        var changed = await ReadViewport();
        if (!changed)
            return;

        viewStart = Clamp(viewStart);
        await DrawCore();
        await InvokeAsync(StateHasChanged);
    }

    private async Task OpenFile(InputFileChangeEventArgs args)
    {
        loadGeneration++;
        studyClientName = "";
        studySenderName = "";
        studySex = "";
        studyAgeYears = null;
        studyAgeMonths = null;
        studyDiagnosis = "";
        studyNote = "";
        studyRequestedAt = null;
        studyMinutes = null;
        studyListRubles = null;
        studyAgreedRubles = null;
        studyWaitMinutes = null;
        infoOpen = false;
        conclusion = "";
        conclusionDraft = "";
        conclusionOpen = false;
        conclusionMessage = null;
        if (StudyId is not null)
            await OnLeaveStudy.InvokeAsync();
        var file = args.File;
        loading = true;
        loadingCaption = "Читаю файл…";
        error = null;
        await InvokeAsync(StateHasChanged);
        try
        {
            if (await TryOpenLocalWindow(file))
            {
                studyVideoUrl = null;
                await ApplyStudyVideo();
                return;
            }

            if (file.Size > MaxBytes)
            {
                error = "Файл больше 256 МБ и не открылся окном. Целиком в память он не помещается.";
                return;
            }

            var buffer = new MemoryStream(capacity: (int)Math.Min(file.Size, int.MaxValue));
            await using (var input = file.OpenReadStream(MaxBytes))
                await input.CopyToAsync(buffer);
            buffer.Position = 0;
            var opened = EdfReader.Open(buffer);
            Swap(opened, buffer, file.Name);
            studyVideoUrl = null;
            await ApplyStudyVideo();
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }
        finally
        {
            loading = false;
            redrawQueued = recording is not null;
        }
    }

    private async Task OnUv(ChangeEventArgs args)
    {
        uvPerMm = double.Parse(args.Value?.ToString() ?? "7", invariant);
        await DrawCore();
    }

    private async Task OnPolyUnits(TraceLead lead, ChangeEventArgs args)
    {
        polyUnits[lead.Key] = double.Parse(args.Value?.ToString() ?? "1", invariant);
        await DrawCore();
    }

    private async Task OnSpeed(ChangeEventArgs args)
    {
        mmPerSec = double.Parse(args.Value?.ToString() ?? "30", invariant);
        viewStart = Clamp(viewStart);
        InvalidateCache();
        await DrawCore();
    }

    private async Task OnHighPass(ChangeEventArgs args)
    {
        highPass = ParseOptional(args.Value);
        InvalidateCache();
        await DrawCore();
    }

    private async Task OnLowPass(ChangeEventArgs args)
    {
        lowPass = ParseOptional(args.Value);
        InvalidateCache();
        await DrawCore();
    }

    private void OnMontage(ChangeEventArgs args)
    {
        montage = args.Value?.ToString() is Montage.Longitudinal or Montage.Transverse
            ? args.Value.ToString()!
            : Montage.Monopolar;
        hiddenChannels.Clear();
        ClearMark();
        InvalidateCache();
        // Подсказка про пары вырастает в шапке только на следующей отрисовке и уменьшает бумагу.
        // Высоту ряда считаем уже по новой бумаге, иначе нижняя строка — поликанал — уходит под обрез.
        redrawQueued = true;
    }

    private async Task OnNotch(ChangeEventArgs args)
    {
        var parsed = ParseOptional(args.Value);
        notchHz = parsed is 50 or 60 ? parsed : null;
        InvalidateCache();
        await DrawCore();
    }

    private void Slide(ChangeEventArgs args)
    {
        if (!double.TryParse(args.Value?.ToString(), NumberStyles.Float, invariant, out var value))
            return;
        // Playback rewrites the range every frame. That echo is the playhead itself.
        if (playing && Math.Abs(value - viewStart) < 0.5)
            return;
        viewStart = Clamp(value);
        var generation = ++slideGeneration;
        if (slideBusy)
            return;
        slideBusy = true;
        _ = RunSlide(generation);
    }

    private async Task RunSlide(int generation)
    {
        try
        {
            await StopPlayback();
            while (true)
            {
                var seen = slideGeneration;
                await FollowView();
                if (seen == slideGeneration)
                    return;
            }
        }
        finally
        {
            if (generation == slideGeneration)
                slideBusy = false;
            else
                _ = RunSlide(slideGeneration);
        }
    }

    private async Task TogglePlayback()
    {
        if (playing)
            await StopPlayback();
        else
            await StartPlayback();
    }

    private async Task StartPlayback()
    {
        if (playing || recording is null || module is null)
            return;
        if (viewStart >= MaxStart - 0.02)
            viewStart = 0;
        playing = true;
        glideDirection = 1;
        playGeneration++;
        try
        {
            await module.InvokeVoidAsync("playVideo");
            await module.InvokeVoidAsync("playFrom", viewStart, MaxStart);
        }
        catch (JSException)
        {
            playing = false;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task<bool> RevealPlayhead()
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id))
            return false;
        try
        {
            await module.InvokeVoidAsync("notePlayhead", viewStart);
            return await module.InvokeAsync<bool>("reveal", viewStart);
        }
        catch (JSException)
        {
            return false;
        }
    }

    private async Task StopPlayback()
    {
        var was = playing;
        playing = false;
        playGeneration++;
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("stopGlide");
                await module.InvokeVoidAsync("clearPlayhead");
            }
            catch (JSException)
            {
            }

            if (was)
                await module.InvokeVoidAsync("pauseVideo");
        }

        if (was)
            await InvokeAsync(StateHasChanged);
    }

    [JSInvokable]
    public async Task OnGlide(double start, bool done)
    {
        if (!playing || recording is null)
            return;
        viewStart = done ? MaxStart : Clamp(start);
        if (done)
        {
            await RevealPlayhead();
            await StopPlayback();
            return;
        }

        if (module is not null)
            _ = module.InvokeVoidAsync("seekVideo", viewStart);
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    [JSInvokable]
    public void OnGlideNeed(double start)
    {
        if (!playing || recording is null)
            return;
        viewStart = Clamp(start);
        glideDirection = 1;
        if (GlideNeedsStrip())
            KickStrip();
    }

    [JSInvokable]
    public async Task OnPlayback(bool start)
    {
        if (start)
            await StartPlayback();
        else
            await StopPlayback();
    }

    [JSInvokable]
    public async Task OnVideoScrub(double eegSeconds)
    {
        await StopPlayback();
        viewStart = Clamp(eegSeconds);
        await DrawCore();
        await InvokeAsync(StateHasChanged);
    }

    private static readonly string[] Labels =
    [
        "Острая волна",
        "Острая-медленная волна",
        "Спайк",
        "Спайк-медленная волна",
        "Полиспайк",
        "Полиспайк-медленная волна",
    ];

    private async Task ToggleRuler()
    {
        rulerOn = !rulerOn;
        if (rulerOn)
            labelOn = false;
        await CloseLabelMenu();
        if (rulerOn)
            return;
        ClearMark();
        await DrawCore();
    }

    private async Task ToggleAmplitude()
    {
        amplitudeOn = !amplitudeOn;
        waveTip = null;
        hoverX = -1;
        if (!amplitudeOn)
            await ClearCross();
    }

    private async Task ToggleLabel()
    {
        labelOn = !labelOn;
        if (labelOn)
            rulerOn = false;
        await CloseLabelMenu();
        ClearMark();
        await DrawCore();
    }

    private void OpenReport()
    {
        if (reportOpen || reportPreparing)
            return;
        if (string.IsNullOrWhiteSpace(reportDraft.PatientName))
            ApplyPassport();
        if (rhythmReady)
        {
            reportOpen = true;
            return;
        }

        reportPreparing = true;
        if (windowed && rhythmTask is null)
            BeginRhythm();
    }

    private void ApplyPassport()
    {
        reportDraft.PatientName = studyClientName;
        reportDraft.Sex = studySex;
        reportDraft.Diagnosis = studyDiagnosis;
        if (!string.IsNullOrWhiteSpace(conclusion))
            reportDraft.Conclusion = conclusion.Trim();
        if (studyAgeYears is int years)
        {
            reportDraft.Age = years;
            reportDraft.AgeMonths = years < 2 ? studyAgeMonths ?? 0 : 0;
        }
    }

    private void CloseReport() => reportOpen = false;

    private async Task PointerDown(PointerEventArgs args)
    {
        await StopPlayback();
        if (recording is null || module is null || args.Button != 0)
            return;
        await ClearCross();
        if (labelOn)
        {
            labelDrag = true;
            markChannel = -1;
            markStart = TimeAt(args.OffsetX);
            markEnd = markStart;
            markTopPx = args.OffsetY;
            markBottomPx = args.OffsetY;
            markText = null;
            await module.InvokeVoidAsync("capture", canvas, args.PointerId);
            await ShowMark();
            return;
        }

        if (rulerOn)
        {
            rulerDrag = true;
            markChannel = ChannelAt(args.OffsetY);
            markStart = TimeAt(args.OffsetX);
            markEnd = markStart;
            markText = null;
            await module.InvokeVoidAsync("capture", canvas, args.PointerId);
            await ShowMark();
            return;
        }

        panOriginX = args.ClientX;
        panOriginStart = viewStart;
        await module.InvokeVoidAsync("capture", canvas, args.PointerId);
    }

    private async Task PointerMove(PointerEventArgs args)
    {
        if (labelDrag || rulerDrag)
        {
            markEnd = TimeAt(args.OffsetX);
            if (labelDrag)
                markBottomPx = args.OffsetY;
            if (rulerDrag && markStart is double from && markEnd is double to)
                markText = Math.Abs(to - from).ToString("0.00", russian) + " с";
            await ShowMark();
            return;
        }

        if (panOriginX is null)
        {
            if (!amplitudeOn)
            {
                if (waveTip is not null || crossShown)
                {
                    waveTip = null;
                    await ClearCross();
                }

                return;
            }

            if (ShowWave(args))
                await ShowCross();
            return;
        }

        var secondsPerPixel = 1 / (PixelsPerMillimetre * mmPerSec);
        viewStart = Clamp(panOriginStart - (args.ClientX - panOriginX.Value) * secondsPerPixel);
        await FollowView();
    }

    private async Task PointerUp(PointerEventArgs args)
    {
        if (labelDrag)
        {
            labelDrag = false;
            markEnd = TimeAt(args.OffsetX);
            var start = Math.Min(markStart ?? markEnd.Value, markEnd.Value);
            var end = Math.Max(markStart ?? markEnd.Value, markEnd.Value);
            if (end - start < 0.08 && Math.Abs(markBottomPx - markTopPx) < 6)
            {
                var time = (start + end) / 2;
                var glance = Glance(args.OffsetX, args.OffsetY);
                if (glance?.Wave is WaveAt wave)
                {
                    start = glance.Value.Origin + wave.StartSeconds;
                    end = glance.Value.Origin + wave.EndSeconds;
                }
                else
                {
                    start = Math.Max(0, time - 0.12);
                    end = time + 0.12;
                }

                var channel = ChannelAt(args.OffsetY);
                markTopPx = channel * pitchPx;
                markBottomPx = markTopPx + pitchPx;
            }

            pendingStart = start;
            pendingEnd = end;
            markStart = start;
            markEnd = end;
            pendingNote = -1;
            OpenMenuBeside(start, end, markTopPx, markBottomPx);
            await ShowMark();
            return;
        }

        if (rulerDrag)
        {
            rulerDrag = false;
            markEnd = TimeAt(args.OffsetX);
            await FinishMark();
            return;
        }

        panOriginX = null;
    }

    private async Task PointerLeave()
    {
        waveTip = null;
        hoverX = -1;
        await ClearCross();
    }

    private async Task OnWheel(WheelEventArgs args)
    {
        if (recording is null || Shown.Any() is false)
            return;
        var delta = Math.Abs(args.DeltaX) > Math.Abs(args.DeltaY) ? args.DeltaX : args.DeltaY;
        if (Math.Abs(delta) < 1)
            return;
        if (playing)
            await StopPlayback();
        await ClearCross();
        waveTip = null;
        glideDirection = delta > 0 ? 1 : -1;
        viewStart = Clamp(viewStart + delta / 100d * VisibleSeconds * 0.12);
        var shown = false;
        if (module is not null)
        {
            try
            {
                shown = await module.InvokeAsync<bool>("wheelTo", viewStart);
            }
            catch (JSException)
            {
                shown = false;
            }
        }

        if (!shown || GlideNeedsStrip())
            KickStrip();
        await InvokeAsync(StateHasChanged);
    }

    private async Task OpenLabelMenu(MouseEventArgs args)
    {
        if (!labelOn || recording is null)
            return;

        var time = TimeAt(args.OffsetX);
        var lead = LeadAt(args.OffsetY);
        pendingNote = notes.FindIndex(note => time >= Math.Min(note.Start, note.End) && time <= Math.Max(note.Start, note.End) && (note.Lead.Length == 0 || note.Lead == lead.Key));
        if (pendingNote >= 0)
        {
            var note = notes[pendingNote];
            pendingStart = note.Start;
            pendingEnd = note.End;
            var band = Math.Max(1, pitchPx * Math.Max(1, Shown.Count()));
            OpenMenuBeside(note.Start, note.End, note.Top * band, note.Bottom * band);
            return;
        }

        if (labelDrag)
            return;

        pendingStart = Math.Max(0, time - 0.12);
        pendingEnd = time + 0.12;
        pendingNote = -1;
        markChannel = -1;
        markStart = pendingStart;
        markEnd = pendingEnd;
        var row = ChannelAt(args.OffsetY);
        markTopPx = row * pitchPx;
        markBottomPx = markTopPx + pitchPx;
        OpenMenuBeside(pendingStart.Value, pendingEnd.Value, markTopPx, markBottomPx);
        await ShowMark();
    }

    private void OpenMenuBeside(double start, double end, double y0, double y1)
    {
        var seconds = Math.Max(0.05, VisibleSeconds);
        var x0 = (start - viewStart) / seconds * paperWidth;
        var x1 = (end - viewStart) / seconds * paperWidth;
        var top = Math.Min(y0, y1);
        var frameH = Math.Abs(y1 - y0);
        if (frameH < pitchPx * 0.45)
        {
            top = (y0 + y1) / 2 - pitchPx / 2;
            frameH = pitchPx;
        }

        menuFrameX = Math.Min(x0, x1);
        menuFrameY = top;
        menuFrameW = Math.Max(2, Math.Abs(x1 - x0));
        menuFrameH = Math.Max(10, frameH);
        labelMenu = true;
        labelMenuPlaced = false;
        placeLabelMenu = true;
    }

    private string LabelMenuStyle =>
        labelMenuPlaced
            ? $"left:{labelMenuX.ToString("0", invariant)}px;top:{labelMenuY.ToString("0", invariant)}px;max-height:{labelMenuMax.ToString("0", invariant)}px;overflow:auto"
            : "visibility:hidden";

    private async Task ChooseLabel(string name)
    {
        if (pendingStart is not double start || pendingEnd is not double end)
        {
            await CloseLabelMenu();
            return;
        }

        if (pendingNote >= 0 && pendingNote < notes.Count)
            notes.RemoveAt(pendingNote);

        NoteBand(out var top, out var bottom);
        notes.Add(new TapeNote { Start = start, End = end, Name = name, Top = top, Bottom = bottom });
        labelMenu = false;
        ClearMark();
        await DrawCore();
    }

    private async Task RemoveNote()
    {
        if (pendingNote >= 0 && pendingNote < notes.Count)
            notes.RemoveAt(pendingNote);
        labelMenu = false;
        ClearMark();
        await DrawCore();
    }

    private async Task CloseLabelMenu()
    {
        labelMenu = false;
        ClearMark();
        await ShowMark();
    }

    private TraceLead LeadAt(double offsetY)
    {
        var waves = Shown.ToArray();
        if (waves.Length == 0)
            return default;
        return waves[Math.Clamp(ChannelAt(offsetY), 0, waves.Length - 1)];
    }

    private bool ShowWave(PointerEventArgs args)
    {
        if (IsPoly(LeadAt(args.OffsetY)))
        {
            hoverX = args.OffsetX;
            hoverY = args.OffsetY;
            var clear = waveTip is not null || crossLeft is not null;
            waveTip = null;
            crossChannel = -1;
            crossLeft = null;
            crossRight = null;
            return clear;
        }

        if (Math.Abs(args.OffsetX - hoverX) < 3 && Math.Abs(args.OffsetY - hoverY) < 3)
            return false;
        hoverX = args.OffsetX;
        hoverY = args.OffsetY;
        var glance = Glance(args.OffsetX, args.OffsetY);
        if (glance?.Wave is WaveAt wave)
        {
            waveTip = "F= " + wave.FrequencyHz.ToString("0.#", russian) + " Гц, A= " + wave.AmplitudeUv.ToString("0.0", russian) + " мкВ";
            waveTipX = args.ClientX + 14;
            waveTipY = args.ClientY + 16;
        }
        else
            waveTip = null;

        if (glance?.Axis is AxisSpan axis)
        {
            crossChannel = ChannelAt(args.OffsetY);
            crossLeft = glance.Value.Origin + axis.LeftSeconds;
            crossRight = glance.Value.Origin + axis.RightSeconds;
        }
        else
        {
            crossChannel = -1;
            crossLeft = null;
            crossRight = null;
        }

        return true;
    }

    private async Task ShowCross()
    {
        if (module is null)
            return;
        if (crossLeft is not double from || crossRight is not double to || crossChannel < 0)
        {
            await ClearCross();
            return;
        }

        crossShown = true;
        await module.InvokeVoidAsync("showCross", new CrossPayload
        {
            Channel = crossChannel,
            StartSeconds = from,
            EndSeconds = to,
        });
    }

    private async Task ClearCross()
    {
        crossLeft = null;
        crossRight = null;
        crossChannel = -1;
        if (!crossShown || module is null)
            return;
        crossShown = false;
        await module.InvokeVoidAsync("showCross", null);
    }

    private void NoteBand(out double top, out double bottom)
    {
        var count = Math.Max(1, Shown.Count());
        var height = Math.Max(1, pitchPx * count);
        var y0 = Math.Clamp(Math.Min(markTopPx, markBottomPx), 0, height);
        var y1 = Math.Clamp(Math.Max(markTopPx, markBottomPx), 0, height);
        if (y1 - y0 < pitchPx * 0.45)
        {
            var channel = Math.Clamp((int)Math.Floor(((y0 + y1) / 2) / pitchPx), 0, count - 1);
            y0 = channel * pitchPx;
            y1 = y0 + pitchPx;
        }

        top = y0 / height;
        bottom = Math.Min(1, y1 / height);
    }

    private GlanceHit? Glance(double offsetX, double offsetY)
    {
        if (recording is null)
            return null;
        var lead = LeadAt(offsetY);
        if (lead.SampleRateHz <= 0)
            return null;
        var time = TimeAt(offsetX);
        var origin = Math.Max(0, time - 1.3);
        var end = Math.Min(recording.RecordedSpanSeconds, time + 1.3);
        if (end - origin < 0.05)
            return null;
        if (!BytesReady(origin, end - origin))
            return null;
        var samples = ReadLead(lead, new DisplayFilter(highPass, lowPass, notchHz), origin, end - origin);
        var at = time - origin;
        var wave = WaveAt.Measure(samples, lead.SampleRateHz, at);
        var axis = WaveAt.Crossings(samples, lead.SampleRateHz, at);
        return wave is null && axis is null ? null : new GlanceHit(wave, origin, axis);
    }

    private async Task FinishMark()
    {
        if (recording is null || markStart is null || markEnd is null)
            return;

        var start = Math.Min(markStart.Value, markEnd.Value);
        var end = Math.Max(markStart.Value, markEnd.Value);
        markStart = start;
        markEnd = end;
        if (end - start < 0.004)
        {
            ClearMark();
            await ShowMark();
            return;
        }

        var waves = Shown.ToArray();
        if (markChannel < 0 || markChannel >= waves.Length)
        {
            ClearMark();
            await ShowMark();
            return;
        }

        var lead = waves[markChannel];
        var rate = lead.SampleRateHz;
        var filter = new DisplayFilter(highPass, lowPass, notchHz);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var readStart = Math.Max(0, start - pad);
        var readEnd = Math.Min(recording.RecordedSpanSeconds, end + pad);
        double? peak = null;
        await SetBusy(true);
        try
        {
            if (readEnd - readStart >= 1e-6)
            {
                await EnsureBytes(readStart, readEnd - readStart);
                var samples = ReadLead(lead, filter, readStart, readEnd - readStart);
                var from = (int)Math.Round((start - readStart) * rate, MidpointRounding.AwayFromZero);
                var count = (int)Math.Round((end - start) * rate, MidpointRounding.AwayFromZero);
                from = Math.Clamp(from, 0, samples.Length);
                count = Math.Clamp(count, 0, samples.Length - from);
                peak = WaveMeasure.PeakToPeak(samples.AsSpan(from, count));
            }
        }
        finally
        {
            await SetBusy(false);
        }

        markText = peak is null
            ? (end - start).ToString("0.00", russian) + " с"
            : (end - start).ToString("0.00", russian) + " с  " + peak.Value.ToString("0.00", russian) + " мкВ";
        await ShowMark();
    }

    private async Task ShowMark()
    {
        if (module is null)
            return;
        await module.InvokeVoidAsync("moveMark", CurrentMark());
    }

    private MarkPayload? CurrentMark() =>
        markStart is double markFrom && markEnd is double markTo
            ? new MarkPayload
            {
                StartSeconds = markFrom,
                EndSeconds = markTo,
                Channel = markChannel,
                Text = markText,
                Top = markTopPx,
                Bottom = markBottomPx,
            }
            : null;

    private async Task MeasureAndDraw()
    {
        if (module is null || string.IsNullOrEmpty(paper.Id))
            return;
        try
        {
            await module.InvokeVoidAsync("letPaint");
        }
        catch (JSException)
        {
        }

        var changed = await ReadViewport();
        viewStart = Clamp(viewStart);
        await DrawCore();
        if (await ReadViewport())
            changed = true;
        if (changed)
            StateHasChanged();
    }

    private async Task<bool> ReadViewport()
    {
        var js = module ?? throw new InvalidOperationException();
        var width = await js.InvokeAsync<int>("width", paper);
        var height = string.IsNullOrEmpty(stage.Id) ? 0 : await js.InvokeAsync<int>("height", stage);
        var changed = false;
        if (width >= 40 && width != paperWidth)
        {
            paperWidth = width;
            changed = true;
        }

        if (height >= 40 && height != stageHeight)
        {
            stageHeight = height;
            changed = true;
        }

        var nextPitch = ChannelPitch.Fit(stageHeight, Shown.Count());
        if (Math.Abs(nextPitch - pitchPx) > 0.1)
        {
            pitchPx = nextPitch;
            changed = true;
        }

        return changed;
    }

    private async Task DrawCore(bool quiet = false)
    {
        stripOrigin = -1;
        stripSpan = 0;
        if (module is not null && recording is not null)
            _ = module.InvokeVoidAsync("seekVideo", Clamp(viewStart));
        await EnsureStrip(quiet);
        if (AeegReady)
            await PaintAeeg();
        KickPump();
    }

    private async Task FollowView()
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id))
            return;

        viewStart = Clamp(viewStart);
        _ = module.InvokeVoidAsync("seekVideo", viewStart);
        var shown = false;
        try
        {
            shown = await module.InvokeAsync<bool>("reveal", viewStart);
        }
        catch (JSException)
        {
            shown = false;
        }

        if (shown && !StripNearEdge())
            return;

        await EnsureStrip(quiet: shown);
    }

    private bool StripNearEdge()
    {
        if (stripSpan <= 0 || stripOrigin < 0 || recording is null)
            return true;

        var visible = VisibleSeconds;
        var margin = visible * (windowed ? 0.12 : playing ? 0.85 : 0.3);
        var before = viewStart - stripOrigin;
        var after = stripOrigin + stripSpan - (viewStart + visible);
        var canBack = stripOrigin > 0.05;
        var canForward = stripOrigin + stripSpan < recording.RecordedSpanSeconds - 0.05;
        return (canBack && before < margin) || (canForward && after < margin);
    }

    private async Task EnsureStrip(bool quiet)
    {
        var ticket = ++stripTicket;
        while (stripLock && ticket == stripTicket)
            await Task.Delay(15);
        if (ticket != stripTicket)
            return;

        stripLock = true;
        var want = stripWant;
        var instant = held is not DownloadHold hold || hold.File.Complete;
        var announce = false;
        if (!instant && windowed)
            announce = !quiet && WindowNeedsPaint();
        else if (!instant && TryStrip(out var origin, out var span))
            announce = !quiet && StripNeedsWork(origin, span);
        if (announce)
            await SetBusy(true);
        try
        {
            if (instant || windowed)
            {
                await DrawWindow(ticket);
                return;
            }

            for (var pass = 0; pass < 2 && ticket == stripTicket; pass++)
            {
                await DrawStrip(ticket);
                if (ticket != stripTicket || module is null)
                    return;
                if (await module.InvokeAsync<bool>("reveal", Clamp(viewStart)))
                    return;
            }
        }
        catch (JSException)
        {
        }
        catch (JSDisconnectedException)
        {
        }
        catch (IOException exception)
        {
            if (ticket == stripTicket)
                error = exception.Message;
        }
        finally
        {
            stripLock = false;
            if (announce)
                await SetBusy(false);
            if (stripWant != want && GlideNeedsStrip())
                _ = EnsureStrip(quiet: true);
        }
    }

    private void KickStrip()
    {
        stripWant++;
        if (!stripLock)
            _ = EnsureStrip(quiet: true);
    }

    private bool Covers(double start)
    {
        if (recording is null || stripSpan <= 0 || stripOrigin < 0)
            return false;

        var visible = Math.Min(VisibleSeconds, Math.Max(0.05, recording.RecordedSpanSeconds - start));
        return start >= stripOrigin - 0.03 && start + visible <= stripOrigin + stripSpan + 0.08;
    }

    private bool GlideNeedsStrip()
    {
        if (recording is null)
            return false;

        var start = Clamp(viewStart);
        if (!Covers(start))
            return true;

        var visible = VisibleSeconds;
        var margin = visible * (playing ? 1.05 : 1.15);
        var before = start - stripOrigin;
        var shown = Math.Min(visible, Math.Max(0, recording.RecordedSpanSeconds - start));
        var after = stripOrigin + stripSpan - (start + shown);
        var canBack = glideDirection < 0 && stripOrigin > 0.05;
        var canForward = (playing || glideDirection >= 0)
            && stripOrigin + stripSpan < recording.RecordedSpanSeconds - 0.05;
        return (canBack && before < margin) || (canForward && after < margin);
    }

    private async Task Breathe(bool force = false)
    {
        if (module is null)
            return;

        var now = Environment.TickCount64;
        if (!force && now - breathedAt < 48)
            return;

        breathedAt = now;
        await module.InvokeVoidAsync("breathe");
    }

    private async Task SetBusy(bool on)
    {
        if (module is null)
            return;
        await module.InvokeVoidAsync("busy", on);
    }

    private bool WindowNeedsPaint()
    {
        if (recording is null || stripSpan <= 0 || stripOrigin < 0)
            return true;

        var visible = VisibleSeconds;
        var margin = visible * 0.25;
        return viewStart < stripOrigin + margin || viewStart + visible > stripOrigin + stripSpan - margin;
    }

    private async Task DrawWindow(int ticket)
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id) || !TryGlide(out var origin, out var span))
            return;

        var filter = new DisplayFilter(highPass, lowPass, notchHz);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var readStart = Math.Max(0, origin - pad);
        var readSeconds = Math.Max(0.05, Math.Min(recording.RecordedSpanSeconds, origin + span + pad) - readStart);
        if (ticket != stripTicket)
            return;

        var waves = Shown.ToArray();
        if (waves.Length == 0)
            return;

        var visible = VisibleSeconds;
        var columns = Math.Max(1, (int)Math.Round((origin + span) * PixelsPerSecond) - (int)Math.Round(origin * PixelsPerSecond));
        var onPage = held is LocalSlice || (windowed && !string.IsNullOrEmpty(StudyId));
        byte[]? packed = null;
        PaintMeta[]? metas = null;
        if (!onPage)
        {
            packed = new byte[waves.Length * columns * 8];
            metas = new PaintMeta[waves.Length];
            for (var i = 0; i < waves.Length; i++)
            {
                if (ticket != stripTicket)
                    return;
                var samples = ReadLead(waves[i], filter, readStart, readSeconds);
                var (from, count) = TapeTiles.Slice(readStart, origin, span, waves[i].SampleRateHz, samples.Length);
                if (count > 0)
                    PackColumns(samples.AsSpan(from, count), packed, i * columns * 8, columns);
                else
                    PackGap(packed, i * columns * 8, columns);
                var poly = IsPoly(waves[i]);
                metas[i] = new PaintMeta
                {
                    Units = poly ? PolyUnits(waves[i]) : 0,
                    Clip = poly,
                    Color = poly ? PolyInk : "",
                };
            }

            if (ticket != stripTicket)
                return;
        }

        var frame = new DrawFrame
        {
            UvPerMm = uvPerMm,
            PxPerMm = PixelsPerMillimetre,
            PitchPx = pitchPx,
            StartSeconds = origin,
            VisibleSeconds = span,
            ViewSeconds = visible,
            ShownSeconds = Clamp(viewStart),
            StripPixels = columns,
            TraceHeight = RowPx * waves.Length,
            Count = waves.Length,
            Probes = probeMarks,
            ProbeLanePx = ProbeLanePx,
            TotalSeconds = recording.RecordedSpanSeconds,
            CaliperUv = CaliperUv,
            MmPerSec = mmPerSec,
            SheetSeconds = SheetSeconds,
            Notes = NotePayloads(waves),
            Breaks = breakTimes,
        };
        if (onPage)
        {
            try
            {
                await module.InvokeVoidAsync(
                    "paintWindow",
                    canvas,
                    string.IsNullOrEmpty(rulerCanvas.Id) ? null : rulerCanvas,
                    string.IsNullOrEmpty(studyScale.Id) ? null : studyScale,
                    frame,
                    WindowOrder(waves, filter, readStart, readSeconds, origin, span, columns),
                    CurrentMark());
            }
            catch (JSException)
            {
                if (ticket == stripTicket)
                    error = "Окно записи не открылось.";
                return;
            }
        }
        else
        {
            await module.InvokeVoidAsync(
                "paintPacked",
                canvas,
                string.IsNullOrEmpty(rulerCanvas.Id) ? null : rulerCanvas,
                string.IsNullOrEmpty(studyScale.Id) ? null : studyScale,
                null,
                frame,
                packed,
                metas,
                CurrentMark());
        }
        if (ticket != stripTicket)
            return;
        paintedProbes = probeMarks.Length;
        stripOrigin = origin;
        stripSpan = span;
        if (!string.IsNullOrEmpty(stage.Id) && !string.IsNullOrEmpty(timebar.Id))
        {
            var gutter = await module.InvokeAsync<int>("scrollbar", stage);
            await module.InvokeVoidAsync("padRight", timebar, gutter);
        }
    }

    private PageOrder WindowOrder(TraceLead[] waves, DisplayFilter filter, double readStart, double readSeconds, double origin, double span, int columns)
    {
        var source = recording ?? throw new InvalidOperationException();
        var file = held is LocalSlice;
        var (from, to) = file ? source.ByteWindow(readStart, readSeconds) : (0L, 0L);
        var wanted = new List<int>();
        foreach (var lead in waves)
        {
            if (lead.Grid1 >= 0 && !wanted.Contains(lead.Grid1))
                wanted.Add(lead.Grid1);
            if (lead.Grid2 >= 0 && !wanted.Contains(lead.Grid2))
                wanted.Add(lead.Grid2);
        }

        var signals = new PageSignal[wanted.Count];
        for (var i = 0; i < wanted.Count; i++)
        {
            var index = wanted[i];
            var signal = source.Signals[index];
            signals[i] = new PageSignal
            {
                Index = index,
                Offset = SignalOffset(index),
                SamplesPerRecord = signal.SamplesPerRecord,
                Rate = signal.SampleRateHz ?? 0,
                DigitalMin = signal.DigitalMin,
                DigitalSpan = signal.DigitalMax - signal.DigitalMin,
                PhysicalMin = signal.PhysicalMin,
                PhysicalSpan = signal.PhysicalMax - signal.PhysicalMin,
            };
        }

        var recordIndex = 0;
        double[] windowOnsets = [];
        if (file && source.Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD && recordOnsets.Length == source.DataRecordCount)
        {
            var (first, last) = source.RecordsOverlapping(readStart, readSeconds);
            if (last >= first)
            {
                recordIndex = first;
                windowOnsets = recordOnsets[first..(last + 1)];
            }
        }

        var leads = new PageLead[waves.Length];
        for (var i = 0; i < waves.Length; i++)
        {
            var lead = waves[i];
            var poly = IsPoly(lead);
            leads[i] = new PageLead
            {
                A = lead.Grid1,
                B = lead.Grid2,
                Rate = lead.SampleRateHz,
                Units = poly ? PolyUnits(lead) : 0,
                Clip = poly,
                Color = poly ? PolyInk : "",
                Factor = poly ? VoltageFactor(lead) : 1,
                Stages = LeadStages(lead, filter),
            };
        }

        return new PageOrder
        {
            Source = file ? "file" : "study",
            StudyId = StudyId ?? "",
            ReadStart = readStart,
            ReadSeconds = readSeconds,
            Origin = origin,
            Span = span,
            Columns = columns,
            ByteFrom = from,
            ByteTo = to,
            DataOrigin = source.AnnotationOrigin,
            RecordBytes = source.AnnotationStride,
            RecordSeconds = source.RecordDurationSeconds,
            BytesPerSample = source.BytesPerSample,
            Records = source.DataRecordCount,
            RecordIndex = recordIndex,
            Onsets = windowOnsets,
            Signals = signals,
            Leads = leads,
        };
    }

    private int SignalOffset(int index)
    {
        var source = recording ?? throw new InvalidOperationException();
        var offset = 0;
        var width = source.BytesPerSample;
        for (var i = 0; i < index && i < source.Signals.Count; i++)
            offset += source.Signals[i].SamplesPerRecord * width;
        return offset;
    }

    private double[][] LeadStages(TraceLead lead, DisplayFilter filter)
    {
        if (IsPoly(lead))
        {
            return PolyLead.RoundsForDisplay(lead.Label)
                ? DisplayFilterEngine.Coefficients(lead.SampleRateHz, new DisplayFilter(null, PolyLead.PulseDisplayLowPassHz, null))
                : [];
        }

        if (filter.HighPassHz is null && filter.LowPassHz is null && filter.NotchHz is null)
            return [];

        return DisplayFilterEngine.Coefficients(lead.SampleRateHz, filter);
    }

    private static void PackGap(byte[] packed, int offset, int columns)
    {
        for (var column = 0; column < columns; column++)
        {
            BitConverter.TryWriteBytes(packed.AsSpan(offset + column * 8), float.NaN);
            BitConverter.TryWriteBytes(packed.AsSpan(offset + column * 8 + 4), float.NaN);
        }
    }

    private static void PackColumns(ReadOnlySpan<double> samples, byte[] packed, int offset, int columns)
    {
        for (var column = 0; column < columns; column++)
        {
            var from = (int)((long)column * samples.Length / columns);
            var to = (int)((long)(column + 1) * samples.Length / columns);
            if (to <= from)
                to = Math.Min(samples.Length, from + 1);

            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            var any = false;
            for (var i = from; i < to; i++)
            {
                var value = samples[i];
                if (double.IsNaN(value))
                    continue;
                any = true;
                if (value < min)
                    min = value;
                if (value > max)
                    max = value;
            }

            var at = offset + column * 8;
            if (!any)
            {
                BitConverter.TryWriteBytes(packed.AsSpan(at), float.NaN);
                BitConverter.TryWriteBytes(packed.AsSpan(at + 4), float.NaN);
            }
            else
            {
                BitConverter.TryWriteBytes(packed.AsSpan(at), (float)min);
                BitConverter.TryWriteBytes(packed.AsSpan(at + 4), (float)max);
            }
        }
    }

    private bool TryGlide(out double origin, out double span)
    {
        origin = 0;
        span = 0;
        if (recording is null || paperWidth < 40)
            return false;

        var visible = VisibleSeconds;
        var shown = Clamp(viewStart);
        var screens = Math.Min(4d, 8192d / paperWidth);
        if (screens < 1)
            screens = 1;
        var behindShare = playing
            ? 0.45
            : glideDirection < 0
                ? Math.Min(2.2, Math.Max(0, screens - 1))
                : 1;
        var pps = PixelsPerSecond;
        var rawOrigin = Math.Max(0, shown - visible * behindShare);
        var rawEnd = Math.Min(recording.RecordedSpanSeconds, rawOrigin + visible * screens);
        var covered = Math.Min(visible, Math.Max(0, recording.RecordedSpanSeconds - shown));
        if (rawEnd < shown + covered - 0.001)
        {
            rawOrigin = Math.Max(0, shown + covered - visible * screens);
            rawEnd = Math.Min(recording.RecordedSpanSeconds, rawOrigin + visible * screens);
        }

        // Snap to the paper's pixel grid so the next strip continues the same seconds.
        origin = pps > 0 ? Math.Floor(rawOrigin * pps) / pps : rawOrigin;
        var end = pps > 0 ? Math.Ceiling(rawEnd * pps) / pps : rawEnd;
        if (end > recording.RecordedSpanSeconds)
            end = recording.RecordedSpanSeconds;
        if (end < shown + covered)
        {
            origin = Math.Max(0, shown + covered - (end - origin));
            if (pps > 0)
                origin = Math.Floor(origin * pps) / pps;
        }

        span = end - origin;
        return span >= 0.05;
    }

    private async Task DrawStrip(int ticket)
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id) || !TryStrip(out var origin, out var span))
            return;

        var epoch = cacheEpoch;
        EnsureGrid();
        if (chunks.Length == 0 || ticket != stripTicket || epoch != cacheEpoch)
            return;

        var first = TapeTiles.IndexAt(origin, chunks.Length);
        var last = TapeTiles.IndexAt(Math.Max(origin, origin + span - 1e-9), chunks.Length);
        for (var i = first; i <= last; i++)
        {
            if (ticket != stripTicket || epoch != cacheEpoch)
                return;
            if (chunks[i] is null)
                await ComputeChunk(i, epoch);
        }

        if (ticket != stripTicket || epoch != cacheEpoch)
            return;

        var visible = VisibleSeconds;
        var shown = Clamp(viewStart);
        var columns = Math.Max(1, TapeTiles.ColumnAt(origin + span, PixelsPerSecond) - TapeTiles.ColumnAt(origin, PixelsPerSecond));
        var waves = Shown.ToArray();
        if (waves.Length == 0)
            return;

        var frame = new DrawFrame
        {
            UvPerMm = uvPerMm,
            PxPerMm = PixelsPerMillimetre,
            PitchPx = pitchPx,
            StartSeconds = origin,
            VisibleSeconds = span,
            ViewSeconds = visible,
            ShownSeconds = shown,
            StripPixels = columns,
            TraceHeight = RowPx * waves.Length,
            Count = waves.Length,
            Probes = probeMarks,
            ProbeLanePx = ProbeLanePx,
            TotalSeconds = recording.RecordedSpanSeconds,
            CaliperUv = CaliperUv,
            MmPerSec = mmPerSec,
            SheetSeconds = SheetSeconds,
            Notes = NotePayloads(waves),
            Breaks = breakTimes,
        };
        await module.InvokeVoidAsync("beginDraft", canvas, frame);
        var open = true;
        try
        {
            for (var i = 0; i < waves.Length; i++)
            {
                if (ticket != stripTicket)
                    return;
                var channel = Stitch(waves[i], origin, span, columns);
                var poly = IsPoly(waves[i]);
                await module.InvokeVoidAsync(
                    "draftChannel",
                    i,
                    channel.Lower,
                    channel.Upper,
                    poly ? PolyUnits(waves[i]) : 0,
                    poly,
                    poly ? PolyInk : "");
                await Breathe();
            }

            if (ticket != stripTicket)
                return;

            if (!string.IsNullOrEmpty(stage.Id) && !string.IsNullOrEmpty(timebar.Id))
            {
                var gutter = await module.InvokeAsync<int>("scrollbar", stage);
                await module.InvokeVoidAsync("padRight", timebar, gutter);
            }

            await module.InvokeVoidAsync("commitDraft", canvas, CurrentMark());
            open = false;
            if (ticket != stripTicket)
                return;
            stripOrigin = origin;
            stripSpan = span;
            paintedProbes = probeMarks.Length;
            if (!string.IsNullOrEmpty(rulerCanvas.Id))
                await module.InvokeVoidAsync("drawRuler", rulerCanvas, frame);
            if (!string.IsNullOrEmpty(studyScale.Id))
                await module.InvokeVoidAsync("drawStudyScale", studyScale, frame);
        }
        finally
        {
            if (open)
                await module.InvokeVoidAsync("cancelDraft");
        }
    }

    private ChannelPayload RasterLead(TraceLead lead, DisplayFilter filter, double pad, double start, double seconds, int columns)
    {
        var rate = lead.SampleRateHz;
        var readStart = Math.Max(0, start - pad);
        var readEnd = Math.Min(recording!.RecordedSpanSeconds, start + seconds + pad);
        if (readEnd - readStart < 1e-6)
            return Blank(columns);

        var samples = ReadLead(lead, filter, readStart, readEnd - readStart);
        var (from, count) = TapeTiles.Slice(readStart, start, seconds, rate, samples.Length);
        if (count <= 0)
            return Blank(columns);

        var slice = new double[count];
        Array.Copy(samples, from, slice, 0, count);
        var raster = TraceRaster.Decimate(slice, columns);
        return new ChannelPayload
        {
            Lower = Box(raster.Lower),
            Upper = Box(raster.Upper),
        };
    }

    private void Swap(EdfRecording opened, IDisposable buffer, string name, bool remoteWindow = false)
    {
        playing = false;
        playGeneration++;
        if (module is not null)
            _ = module.InvokeVoidAsync("dropStrips");
        recording?.Dispose();
        held?.Dispose();
        recording = opened;
        held = buffer;
        fileName = name;
        windowed = remoteWindow;
        pane = null;
        InvalidateCache();
        viewStart = 0;
        stripOrigin = -1;
        stripSpan = 0;
        paintedProbes = 0;
        if (videoSeconds is not null)
        {
            videoMode = null;
            _ = RealignAfterSwap();
        }

        reportOpen = false;
        reportDraft = new ReportDraft();
        ApplyPassport();
        hiddenChannels.Clear();
        polyUnits.Clear();
        polySwing.Clear();
        aeegSeries = null;
        aeegVersion++;
        aeegTicket++;
        aeegOn = false;
        aeegBusy = false;
        aeegPinned = false;
        aeegHover = false;
        aeegPainted = "";
        aeegNote = null;
        uvPerMm = 7;
        montage = Montage.Monopolar;
        ClearMark();
        notes.Clear();
        labelMenu = false;
        waveTip = null;
        shotsOpen = false;
        shotIds.Clear();
        shotListEpoch++;
        shotIndex = 0;
        shotNote = null;
        _ = DropShotUrl();
        if (remoteWindow)
        {
            probeMarks = [];
            protocolProbes = [];
            DropRhythm();
        }
        else if (buffer is DownloadHold download && !download.File.Complete)
        {
            probeMarks = [];
            protocolProbes = [];
            DropRhythm();
            _ = FinishIncoming(download, loadGeneration);
        }
        else
        {
            ReadProbeMarks();
            BeginRhythm();
        }

        AdoptBreaks();
    }

    private void AdoptBreaks()
    {
        if (recording is null || recording.Kind is not (EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD))
        {
            recordOnsets = [];
            breakTimes = [];
            breakNote = null;
            return;
        }

        recordOnsets = recording.CopyOnsets();
        breakTimes = recording.Breaks().ToArray();
        toastClosed.Remove("break\n" + BreakNote);
        breakNote = BreakNote;
    }

    private async Task ApplyMarksLater(Task<StudyMark[]> marksTask, int generation)
    {
        StudyMark[] marks;
        try
        {
            marks = await marksTask;
        }
        catch (Exception)
        {
            return;
        }

        if (generation != loadGeneration || !windowed)
            return;

        probeMarks = marks
            .Where(item => item.Duration is > 0 && !string.IsNullOrWhiteSpace(item.Text))
            .OrderBy(item => item.Onset)
            .Select(item => new ProbeSpan
            {
                Start = item.Onset,
                Seconds = item.Duration!.Value,
                Name = item.Text!.Trim(),
            })
            .ToArray();
        protocolProbes = probeMarks
            .Select(item => new ProtocolProbe(item.Name, item.Start, item.Seconds))
            .ToArray();
        if (reportPreparing)
            BeginRhythm();
        await InvokeAsync(StateHasChanged);
        RequestProbeInk();
    }

    private async Task FinishIncoming(DownloadHold download, int generation)
    {
        try
        {
            await download.File.WaitAsync(download.File.Length);
        }
        catch (Exception)
        {
            return;
        }

        if (generation != loadGeneration || !ReferenceEquals(held, download) || recording is null)
            return;

        ReadProbeMarks();
        BeginRhythm();
        if (Leads.Any(IsPoly))
            await DrawCore(quiet: true);
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void InvalidateCache()
    {
        cacheEpoch++;
        chunks = [];
        stripOrigin = -1;
        stripSpan = 0;
        stripTicket++;
        if (module is not null)
            _ = module.InvokeVoidAsync("forgetStrips");
    }

    private void EnsureGrid()
    {
        if (recording is null)
        {
            chunks = [];
            return;
        }

        var count = TapeTiles.Count(recording.RecordedSpanSeconds);
        if (chunks.Length != count)
            chunks = new WaveChunk?[count];
    }

    private bool TryWindow(out double origin, out double span)
    {
        origin = 0;
        span = 0;
        if (recording is null || paperWidth < 40)
            return false;

        var visible = VisibleSeconds;
        var shown = Clamp(viewStart);
        var behind = Math.Min(1, visible * 0.2);
        origin = Math.Max(0, shown - behind);
        var ahead = Math.Min(1, visible * 0.2);
        var covered = Math.Min(visible, Math.Max(0, recording.RecordedSpanSeconds - shown));
        span = Math.Min(recording.RecordedSpanSeconds - origin, shown - origin + covered + ahead);
        return span >= 0.05;
    }

    private bool TryStrip(out double origin, out double span)
    {
        origin = 0;
        span = 0;
        if (recording is null || paperWidth < 40)
            return false;

        var visible = VisibleSeconds;
        var shown = Clamp(viewStart);
        var behind = playing ? visible * 0.25 : visible;
        origin = Math.Max(0, shown - behind);
        span = Math.Min(recording.RecordedSpanSeconds - origin, visible * 3);
        if (span < 0.05)
            return false;

        var covered = Math.Min(visible, Math.Max(0, recording.RecordedSpanSeconds - shown));
        if (origin + span < shown + covered)
            origin = Math.Max(0, shown + covered - span);
        return span >= 0.05;
    }

    private bool StripNeedsWork(double origin, double span)
    {
        EnsureGrid();
        if (chunks.Length == 0)
            return false;

        var first = TapeTiles.IndexAt(origin, chunks.Length);
        var last = TapeTiles.IndexAt(Math.Max(origin, origin + span - 1e-9), chunks.Length);
        for (var i = first; i <= last; i++)
        {
            if (chunks[i] is null)
                return true;
        }

        return false;
    }

    private async Task EnsureBytes(double start, double seconds)
    {
        if (windowed)
        {
            await EnsurePane(Math.Max(0, start), Math.Max(0, seconds));
            return;
        }

        if (held is not DownloadHold download || recording is null)
            return;

        var (from, to) = recording.ByteWindow(Math.Max(0, start), Math.Max(0, seconds));
        download.File.Want(from, to);
        await download.File.WaitSpanAsync(from, to);
    }

    private bool BytesReady(double start, double seconds)
    {
        if (windowed)
            return pane is not null && pane.Covers(Math.Max(0, start), Math.Max(0, seconds));

        if (held is not DownloadHold download || recording is null)
            return true;

        var (from, to) = recording.ByteWindow(Math.Max(0, start), Math.Max(0, seconds));
        return download.File.Covers(from, to);
    }

    private async Task EnsurePane(double start, double seconds)
    {
        if (!windowed || recording is null)
            return;

        var pad = DisplayFilterEngine.RecommendedPadSeconds(new DisplayFilter(highPass, lowPass, notchHz));
        var full = recording.RecordedSpanSeconds;
        var needFrom = Math.Max(0, start - pad);
        var needTo = Math.Min(full, start + Math.Max(0, seconds) + pad);
        var need = Math.Max(0.05, needTo - needFrom);
        var fastest = 1d;
        foreach (var lead in Leads)
            fastest = Math.Max(fastest, lead.SampleRateHz);
        var cap = Math.Min(SampleWindow.MaxSeconds, SampleWindow.MaxSamples / fastest);
        if (need > cap)
        {
            needFrom = Math.Max(0, start);
            need = Math.Min(cap, Math.Max(0.05, full - needFrom));
        }

        if (pane is not null && pane.Covers(needFrom, need) && PaneHasLeads())
            return;

        if (held is LocalSlice)
        {
            if (!await InstallLocal(needFrom, need))
                throw new IOException("Окно записи не открылось.");
            var series = new List<SampleSeries>();
            foreach (var lead in Leads)
            {
                AddSeries(series, lead.Grid1, needFrom, need);
                if (lead.Grid2 >= 0)
                    AddSeries(series, lead.Grid2, needFrom, need);
            }

            pane = SampleWindow.Of(needFrom, need, series);
            return;
        }

        if (string.IsNullOrEmpty(StudyId))
            return;

        var next = await Door.StudySamples(StudyId, needFrom, need);
        if (next is null)
            throw new IOException("Окно записи не открылось.");
        pane = next;
    }

    private bool PaneHasLeads()
    {
        if (pane is null)
            return false;
        foreach (var lead in Leads)
        {
            if (!pane.Contains(lead.Grid1))
                return false;
            if (lead.Grid2 >= 0 && !pane.Contains(lead.Grid2))
                return false;
        }

        return true;
    }

    private void AddSeries(List<SampleSeries> series, int index, double start, double seconds)
    {
        if (recording is null || series.Exists(item => item.Index == index))
            return;
        if ((uint)index >= (uint)recording.Signals.Count)
            return;
        var signal = recording.Signals[index];
        if (signal.IsAnnotation || signal.SampleRateHz is not > 0)
            return;
        var taken = recording.ReadPhysical(index, start, seconds);
        series.Add(new SampleSeries(index, taken.SampleRateHz, taken.Samples));
    }

    private async Task<bool> InstallLocal(double start, double seconds)
    {
        if (held is not LocalSlice slice || recording is null || module is null)
            return false;

        var origin = Math.Max(0, start);
        var span = Math.Max(0.05, seconds);
        var (from, to) = recording.ByteWindow(origin, span);
        if (to < from)
            to = from;
        var bytes = await module.InvokeAsync<byte[]>("readFileRange", from, to);
        if (bytes is null || bytes.LongLength < to - from)
            throw new IOException("Кусок файла не прочитался.");
        slice.Window(from, bytes);
        return true;
    }

    private async Task<bool> TryOpenLocalWindow(IBrowserFile file)
    {
        if (module is null || filePicker?.Element is not ElementReference picker || string.IsNullOrEmpty(picker.Id))
            return false;

        long size;
        try
        {
            size = await module.InvokeAsync<long>("keepFile", picker);
        }
        catch (JSException)
        {
            return false;
        }

        if (size <= 0 || size != file.Size)
            return false;

        try
        {
            var head = await module.InvokeAsync<byte[]>("readFileRange", 0, 256);
            var headerLen = HeaderBytes(head);
            if (headerLen < 256 || headerLen > file.Size || headerLen > 256 * 1025)
                return false;
            var header = headerLen <= head.Length
                ? head
                : await module.InvokeAsync<byte[]>("readFileRange", 0, headerLen);
            if (header.Length < headerLen)
                return false;

            var slice = new LocalSlice(file.Size);
            slice.Prefix(header);
            EdfRecording opened;
            try
            {
                opened = EdfReader.Open(slice);
            }
            catch (EdfFormatException)
            {
                slice.Dispose();
                return false;
            }

            if (opened.RecordDurationSeconds <= 0 || opened.DataRecordCount <= 0)
            {
                opened.Dispose();
                slice.Dispose();
                return false;
            }

            List<EdfAnnotation>? indexed = null;
            if (opened.Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
            {
                loadingCaption = "Собираю время блоков…";
                await InvokeAsync(StateHasChanged);
                indexed = [];
                if (!await IndexLocalBreaks(opened, indexed))
                {
                    opened.Dispose();
                    slice.Dispose();
                    return false;
                }
            }

            Swap(opened, slice, file.Name, remoteWindow: true);
            if (indexed is null)
                _ = LoadLocalMarks(loadGeneration);
            else
                ApplyIndexedMarks(indexed);
            return true;
        }
        catch (JSException)
        {
            return false;
        }
    }

    private static int HeaderBytes(byte[] head)
    {
        if (head.Length < 256)
            return 0;
        var text = System.Text.Encoding.ASCII.GetString(head, 184, 8).Trim();
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }

    private async Task ComputeChunk(int index, int epoch)
    {
        if (epoch != cacheEpoch || recording is null)
            return;

        EnsureGrid();
        if ((uint)index >= (uint)chunks.Length || chunks[index] is not null)
            return;

        var total = recording.RecordedSpanSeconds;
        var (origin, span) = TapeTiles.Bounds(index, total);
        if (span <= 0)
            return;

        var filter = new DisplayFilter(highPass, lowPass, notchHz);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var readStart = Math.Max(0, origin - pad);
        var readEnd = Math.Min(total, origin + span + pad);
        await EnsureBytes(readStart, Math.Max(0, readEnd - readStart));
        if (epoch != cacheEpoch || recording is null || (uint)index >= (uint)chunks.Length || chunks[index] is not null)
            return;

        var columns = TapeTiles.Columns(origin, span, PixelsPerSecond);
        var leads = Leads.ToArray();
        var stored = new Dictionary<string, ChannelPayload>(leads.Length, StringComparer.Ordinal);
        foreach (var lead in leads)
        {
            if (epoch != cacheEpoch)
                return;
            stored[lead.Key] = RasterLead(lead, filter, pad, origin, span, columns);
            await Breathe();
        }

        if (epoch != cacheEpoch || (uint)index >= (uint)chunks.Length)
            return;

        chunks[index] = new WaveChunk
        {
            Origin = origin,
            Span = span,
            Leads = stored,
        };
    }

    private ChannelPayload Stitch(TraceLead lead, double origin, double span, int columns)
    {
        var lower = new double?[columns];
        var upper = new double?[columns];
        if (chunks.Length == 0)
            return new ChannelPayload { Lower = lower, Upper = upper };

        var px = PixelsPerSecond;
        var dest0 = TapeTiles.ColumnAt(origin, px);
        var first = TapeTiles.IndexAt(origin, chunks.Length);
        var last = TapeTiles.IndexAt(Math.Max(origin, origin + span - 1e-9), chunks.Length);
        for (var i = first; i <= last; i++)
        {
            var chunk = chunks[i];
            if (chunk is null || !chunk.Leads.TryGetValue(lead.Key, out var part))
                continue;
            CopyColumns(lower, upper, part, TapeTiles.ColumnAt(chunk.Origin, px) - dest0);
        }

        return new ChannelPayload { Lower = lower, Upper = upper };
    }

    private static void CopyColumns(double?[] lower, double?[] upper, ChannelPayload part, int dest)
    {
        var src = 0;
        var dst = dest;
        if (dst < 0)
        {
            src = -dst;
            dst = 0;
        }

        var count = Math.Min(part.Lower.Length - src, lower.Length - dst);
        if (count <= 0 || src >= part.Lower.Length || src >= part.Upper.Length)
            return;

        Array.Copy(part.Lower, src, lower, dst, count);
        Array.Copy(part.Upper, src, upper, dst, count);
    }

    private void KickPump()
    {
        if (windowed || cachePumping || recording is null)
            return;
        if (held is not DownloadHold pending || pending.File.Complete)
            return;
        cachePumping = true;
        _ = Pump();
    }

    private async Task Pump()
    {
        var failed = false;
        try
        {
            while (recording is not null)
            {
                var epoch = cacheEpoch;
                EnsureGrid();
                if (chunks.Length == 0)
                    return;

                var ready = new bool[chunks.Length];
                for (var i = 0; i < chunks.Length; i++)
                    ready[i] = chunks[i] is not null;

                var next = TapeTiles.NextMissing(ready, TapeTiles.IndexAt(viewStart, ready.Length));
                if (next < 0)
                    return;

                while (stripLock && epoch == cacheEpoch)
                    await Task.Delay(15);
                if (recording is null)
                    return;
                if (epoch != cacheEpoch)
                    continue;

                stripLock = true;
                try
                {
                    await ComputeChunk(next, epoch);
                }
                catch (IOException)
                {
                    failed = true;
                    return;
                }
                finally
                {
                    stripLock = false;
                }

                await Task.Delay(1);
            }
        }
        finally
        {
            cachePumping = false;
            if (!failed && recording is not null && HasGap())
                KickPump();
        }
    }

    private bool HasGap()
    {
        EnsureGrid();
        for (var i = 0; i < chunks.Length; i++)
        {
            if (chunks[i] is null)
                return true;
        }

        return false;
    }

    private double[] Curve(int index, double start, double seconds)
    {
        if (windowed && held is not LocalSlice)
            return pane?.Read(index, start, seconds) ?? [];
        return recording!.ReadPhysical(index, start, seconds).Samples;
    }

    private double[] ReadLead(TraceLead lead, DisplayFilter filter, double start, double seconds)
    {
        var samples = Curve(lead.Grid1, start, seconds);
        if (lead.Grid2 >= 0)
            Montage.Subtract(samples, Curve(lead.Grid2, start, seconds));

        if (IsPoly(lead))
            PolyVoltage.ToMicrovolts(samples, VoltageFactor(lead));

        if (PolyLead.RoundsForDisplay(lead.Label))
            DisplayFilterEngine.Apply(samples, lead.SampleRateHz, new DisplayFilter(null, PolyLead.PulseDisplayLowPassHz, null));
        else if (!IsPoly(lead) && (filter.HighPassHz is not null || filter.LowPassHz is not null || filter.NotchHz is not null))
            DisplayFilterEngine.Apply(samples, lead.SampleRateHz, filter);
        return samples;
    }

    private void ClearMark()
    {
        markStart = null;
        markEnd = null;
        markText = null;
        markChannel = 0;
        rulerDrag = false;
    }

    private bool IsShown(TraceLead lead) => !hiddenChannels.Contains(lead.Key);

    private async Task ToggleChannel(TraceLead lead, ChangeEventArgs args)
    {
        if (args.Value is true)
            hiddenChannels.Remove(lead.Key);
        else
            hiddenChannels.Add(lead.Key);
        await VisibilityChanged();
    }

    private async Task ToggleAllChannels(ChangeEventArgs args)
    {
        hiddenChannels.Clear();
        if (args.Value is not true)
        {
            foreach (var lead in Leads)
                hiddenChannels.Add(lead.Key);
        }

        await VisibilityChanged();
    }

    private async Task VisibilityChanged()
    {
        ClearMark();
        if (!Shown.Any())
            return;

        redrawQueued = true;
    }

    private int ChannelAt(double offsetY)
    {
        var count = Shown.Count();
        if (count == 0)
            return 0;
        return Math.Clamp((int)Math.Floor(offsetY / pitchPx), 0, count - 1);
    }

    private double TimeAt(double offsetX)
    {
        if (paperWidth < 1)
            return viewStart;
        return viewStart + offsetX / paperWidth * VisibleSeconds;
    }

    private double Clamp(double seconds) => Math.Clamp(seconds, 0, MaxStart);

    private double? ParseOptional(object? value)
    {
        var text = value?.ToString();
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return double.Parse(text, invariant);
    }

    private static string FormatOptional(double? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private readonly record struct TimeMark(string Text, string Left);

    private IEnumerable<TimeMark> AeegTimeMarks
    {
        get
        {
            if (recording is null || paperWidth < 40)
                yield break;

            var seconds = recording.RecordedSpanSeconds;
            if (seconds <= 0.05)
                yield break;

            var step = ScaleStep(seconds, paperWidth);
            var edge = 36d / paperWidth;
            for (var t = 0d; t <= seconds + 1e-6; t += step)
            {
                var ratio = t / seconds;
                if (ratio < edge || ratio > 1 - edge)
                    continue;

                yield return new TimeMark(FormatScaleClock(t), (ratio * 100).ToString("0.####", invariant) + "%");
            }
        }
    }

    private static double ScaleStep(double seconds, double width)
    {
        var room = width / seconds;
        foreach (var step in new[] { 1d, 5, 10, 30, 60, 300, 600, 1800, 3600, 7200, 21600 })
        {
            if (step * room >= 72)
                return step;
        }

        return 21600;
    }

    private static string FormatScaleClock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return $"{whole / 3600}:{whole / 60 % 60:00}:{whole % 60:00}";
    }

    private static string FormatClock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return $"{whole / 60}:{whole % 60:00}";
    }

    private static string FormatFullClock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return $"{whole / 3600:00}:{whole / 60 % 60:00}:{whole % 60:00}";
    }

    private static ChannelPayload Blank(int columns) => new()
    {
        Lower = new double?[columns],
        Upper = new double?[columns],
    };

    private static double?[] Box(float[] values)
    {
        var boxed = new double?[values.Length];
        for (var i = 0; i < values.Length; i++)
            boxed[i] = float.IsNaN(values[i]) ? null : Math.Round(values[i], 2);
        return boxed;
    }

    public async ValueTask DisposeAsync()
    {
        playing = false;
        playGeneration++;
        recording?.Dispose();
        held?.Dispose();
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("stopGlide");
                await module.InvokeVoidAsync("closeVideo");
            }
            catch (JSException)
            {
            }

            await module.DisposeAsync();
        }

        glideRef?.Dispose();
        resizeRef?.Dispose();
    }

    private const int ProbeLanePx = 22;

    private int paintedProbes;

    private ProbeSpan[] probeMarks = [];

    private NotePayload[] NotePayloads(TraceLead[] waves)
    {
        var list = new List<NotePayload>();
        foreach (var note in notes)
        {
            var channel = -1;
            if (note.Lead.Length > 0)
            {
                channel = Array.FindIndex(waves, lead => lead.Key == note.Lead);
                if (channel < 0)
                    continue;
            }

            list.Add(new NotePayload
            {
                Start = note.Start,
                End = note.End,
                Channel = channel,
                Name = note.Name,
                Circle = note.Circle,
                Amplitude = note.Amplitude,
                Top = note.Top,
                Bottom = note.Bottom,
            });
        }

        return list.ToArray();
    }

    private async Task SetPrintSide(bool landscape)
    {
        printLandscape = landscape;
        if (module is not null)
            await module.InvokeVoidAsync("setSheet", SheetSeconds);
    }

    private void OpenPrint()
    {
        printError = null;
        printFromText = PrintClock(viewStart);
        printToText = PrintClock(viewStart + VisibleSeconds);
        printOpen = true;
    }

    private bool ScreenCrop => printScope is not ("probe" or "span" or "all");

    private bool PrintFits => TryPrintSpan(out _, out var seconds) && (ScreenCrop || seconds <= 45 * 60);

    private string PrintNote
    {
        get
        {
            if (!TryPrintSpan(out _, out var seconds))
                return "Нечего печатать.";
            if (ScreenCrop)
            {
                var page = TracePdf.PageSeconds(printLandscape, mmPerSec);
                var speed = mmPerSec.ToString("0.##", russian);
                var gain = uvPerMm.ToString("0.##", russian);
                return VisibleSeconds <= page + 0.05
                    ? $"С левого края экрана. {speed} мм/с и {gain} мкВ/мм, без растяжения. Весь экран влезает."
                    : $"С левого края экрана. {speed} мм/с и {gain} мкВ/мм, без растяжения. На лист входит {page.ToString("0.#", russian)} с, правее лист кончается.";
            }

            if (seconds > 45 * 60)
                return "Фрагмент длиннее 45 минут. На одном листе он сольётся. Выберите экран, пробу или более короткий промежуток.";
            var fitted = TracePdf.FitMmPerSec(printLandscape, seconds, mmPerSec);
            return fitted < mmPerSec - 0.05
                ? $"Один лист. Чтобы всё поместилось, скорость на листе {fitted.ToString("0.#", russian)} мм/с."
                : "Один лист, скорость как на экране.";
        }
    }

    private bool TryPrintSpan(out double start, out double seconds)
    {
        start = 0;
        seconds = 0;
        if (recording is null)
            return false;
        switch (printScope)
        {
            case "probe" when printProbe >= 0 && printProbe < probeMarks.Length:
                start = probeMarks[printProbe].Start;
                seconds = probeMarks[printProbe].Seconds;
                return seconds > 0;
            case "span" when TryClock(printFromText, out start) && TryClock(printToText, out var end) && end > start:
                seconds = Math.Min(recording.RecordedSpanSeconds, end) - Math.Min(recording.RecordedSpanSeconds, start);
                start = Math.Min(start, recording.RecordedSpanSeconds);
                return seconds > 0.05;
            case "all":
                seconds = recording.RecordedSpanSeconds;
                return seconds > 0;
            default:
                start = viewStart;
                var page = TracePdf.PageSeconds(printLandscape, mmPerSec) * 0.998;
                var room = Math.Max(0, recording.RecordedSpanSeconds - start);
                seconds = Math.Min(VisibleSeconds, Math.Min(room, page));
                return seconds > 0.05;
        }
    }

    private async Task DownloadTrace()
    {
        var bytes = await PrepareTrace();
        if (bytes is null || module is null)
            return;
        var kept = await KeepTape(bytes);
        await module.InvokeVoidAsync("downloadFile", "Лента ЭЭГ.pdf", bytes);
        if (kept)
            printOpen = false;
    }

    private async Task<bool> KeepTape(byte[] bytes)
    {
        if (string.IsNullOrEmpty(StudyId))
            return true;
        if (await Door.SaveTape(StudyId, bytes))
            return true;
        printError = "Лента не сохранилась в запросе.";
        return false;
    }

    private async Task PrintTrace()
    {
        if (printPreparing || module is null)
            return;

        printPreparing = true;
        toastClosed.Remove("prep\n" + PrintPrepNote);
        printPrep = PrintPrepNote;
        try
        {
            await Task.Yield();
            var bytes = await PrepareTrace();
            if (bytes is null)
                return;
            await KeepTape(bytes);
            await module.InvokeVoidAsync("printPdf", bytes);
        }
        finally
        {
            printPrep = null;
            printPreparing = false;
        }
    }

    private void ShowShotToast(string text)
    {
        toastClosed.Remove("shot\n" + text);
        shotNote = text;
    }

    private async Task SaveShot()
    {
        if (shotSaving)
            return;

        shotSaving = true;
        var token = ++shotNoteToken;
        ShowShotToast(ShotSavingNote);
        try
        {
            await Task.Yield();
            if (string.IsNullOrEmpty(StudyId))
            {
                ShowShotToast("Снимок хранится на исследовании. Этот файл открыт с диска.");
                return;
            }

            var bytes = await PrepareTrace();
            if (token != shotNoteToken)
                return;
            if (bytes is null)
            {
                shotNote = null;
                return;
            }

            var saved = await Door.SaveShot(StudyId, bytes);
            if (token != shotNoteToken)
                return;
            if (saved is null)
            {
                ShowShotToast("Не удалось сохранить снимок.");
                return;
            }

            ShowShotToast(ShotSavedNote);
            shotListEpoch++;
            if (!shotIds.Contains(saved))
                shotIds.Add(saved);
            _ = HideShotNote(token);
        }
        finally
        {
            shotSaving = false;
        }
    }

    private async Task HideShotNote(int token)
    {
        await Task.Delay(3000);
        if (token != shotNoteToken || shotNote != ShotSavedNote)
            return;
        shotNote = null;
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task RefreshShotCount()
    {
        var epoch = shotListEpoch;
        var id = StudyId;
        if (string.IsNullOrEmpty(id))
            return;
        var ids = await Door.ListShots(id);
        if (ids is null || epoch != shotListEpoch || id != StudyId)
            return;
        shotIds.Clear();
        shotIds.AddRange(ids);
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task OpenShots()
    {
        shotListEpoch++;
        shotNote = null;
        if (string.IsNullOrEmpty(StudyId))
        {
            shotNote = "Снимки лежат на исследовании. Этот файл открыт с диска.";
            return;
        }

        var ids = await Door.ListShots(StudyId);
        if (ids is null)
        {
            shotNote = "Снимки не открылись.";
            return;
        }

        shotIds.Clear();
        shotIds.AddRange(ids);
        shotsOpen = true;
        if (shotIds.Count == 0)
        {
            await DropShotUrl();
            return;
        }

        await ShowShot(0);
    }

    private async Task ShowShot(int index)
    {
        if (shotIds.Count == 0 || module is null || string.IsNullOrEmpty(StudyId))
        {
            await DropShotUrl();
            return;
        }

        shotIndex = Math.Clamp(index, 0, shotIds.Count - 1);
        var bytes = await Door.ReadShot(StudyId, shotIds[shotIndex]);
        if (bytes is null)
        {
            shotNote = "Снимок не открылся.";
            await DropShotUrl();
            return;
        }

        await DropShotUrl();
        shotUrl = await module.InvokeAsync<string>("blobUrl", bytes, "application/pdf");
    }

    private async Task DeleteShot()
    {
        if (shotBusy || shotIds.Count == 0 || string.IsNullOrEmpty(StudyId))
            return;
        shotListEpoch++;
        shotBusy = true;
        var id = shotIds[shotIndex];
        var gone = await Door.DeleteShot(StudyId, id);
        shotBusy = false;
        if (!gone)
        {
            shotNote = "Не удалось удалить снимок.";
            return;
        }

        shotIds.RemoveAt(shotIndex);
        if (shotIds.Count == 0)
        {
            await DropShotUrl();
            return;
        }

        await ShowShot(Math.Min(shotIndex, shotIds.Count - 1));
    }

    private async Task CloseShots()
    {
        shotsOpen = false;
        await DropShotUrl();
    }

    private async Task DropShotUrl()
    {
        if (shotUrl is null)
            return;
        var url = shotUrl;
        shotUrl = null;
        if (module is not null)
            await module.InvokeVoidAsync("revokeUrl", url);
    }

    private async Task<byte[]?> PrepareTrace()
    {
        printError = null;
        if (module is null || !TryPrintSpan(out var start, out var seconds) || !PrintFits)
        {
            printError = PrintNote;
            return null;
        }

        var waves = Shown.ToArray();
        if (waves.Length == 0)
        {
            printError = "Нечего печатать.";
            return null;
        }

        await SetBusy(true);
        await module.InvokeVoidAsync("breathe");
        try
        {
            await EnsureBytes(start, seconds);
            return TraceBytes(start, seconds, waves);
        }
        catch (Exception)
        {
            printError = "PDF не собрался.";
            return null;
        }
        finally
        {
            await SetBusy(false);
        }
    }

    private byte[] TraceBytes(double start, double seconds, TraceLead[] waves)
    {
        var filter = new DisplayFilter(highPass, lowPass, notchHz);
        var strips = waves.Select(lead => new TraceStrip
        {
            Label = LeadTitle(lead),
            SampleRateHz = lead.SampleRateHz,
            Samples = ReadLead(lead, filter, start, seconds),
            UnitsPerMm = IsPoly(lead) ? PolyUnits(lead) : null,
            Clip = IsPoly(lead),
        }).ToArray();
        var patient = studyClientName?.Trim() ?? "";
        var passport = PatientPassport.Line(studySex, studyAgeYears, studyAgeMonths);
        if (passport.Length > 0)
            patient = patient.Length == 0 ? passport : patient + ", " + passport;
        var rate = waves[0].SampleRateHz;
        var printSpeed = ScreenCrop ? mmPerSec : TracePdf.FitMmPerSec(printLandscape, seconds, mmPerSec);
        var exam = $"{printSpeed.ToString("0.##", russian)} мм/с · {uvPerMm.ToString("0.##", russian)} мкВ/мм · {rate.ToString("0.##", russian)} Гц · ФВЧ {FilterText(highPass)} · ФНЧ {FilterText(lowPass)} · режектор {FilterText(notchHz)}";
        return TracePdf.Create(
            printLandscape,
            patient,
            exam,
            start,
            printSpeed,
            uvPerMm,
            CaliperUv,
            strips,
            protocolProbes,
            NotePayloads(waves).Select(note => new TraceNote
            {
                Start = note.Start,
                End = note.End,
                Channel = note.Channel,
                Name = note.Name,
                Circle = note.Circle,
                Amplitude = note.Amplitude,
                Top = note.Top,
                Bottom = note.Bottom,
            }).ToArray());
    }

    private string FilterText(double? hz) => hz is null ? "выкл" : hz.Value.ToString("0.##", russian) + " Гц";

    private static string PrintClock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds));
        return whole >= 3600
            ? $"{whole / 3600}:{(whole / 60) % 60:00}:{whole % 60:00}"
            : $"{whole / 60}:{whole % 60:00}";
    }

    private static bool TryClock(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var parts = text.Trim().Split(':');
        if (parts.Length == 1)
            return double.TryParse(parts[0].Replace(',', '.'), CultureInfo.InvariantCulture, out seconds) && seconds >= 0;
        if (parts.Length is < 2 or > 3)
            return false;
        double total = 0;
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var piece) || piece < 0)
                return false;
            total = total * 60 + piece;
        }

        seconds = total;
        return true;
    }

    private ProtocolProbe[] protocolProbes = [];

    private int rhythmGeneration;
    private bool rhythmReady;
    private Task<IReadOnlyList<ProbeRhythm>>? rhythmTask;
    private IReadOnlyList<ProbeRhythm> rhythmRows = [];

    private void DropRhythm()
    {
        rhythmGeneration++;
        rhythmTask = null;
        rhythmReady = false;
        rhythmRows = [];
        reportPreparing = false;
    }

    private void BeginRhythm()
    {
        var generation = ++rhythmGeneration;
        rhythmTask = null;
        rhythmReady = false;
        rhythmRows = [];
        var task = MeasureRhythm(generation);
        rhythmTask = task;
        _ = WatchRhythm(task, generation);
    }

    private async Task WatchRhythm(Task<IReadOnlyList<ProbeRhythm>> task, int generation)
    {
        var rows = await task;
        if (generation != rhythmGeneration)
            return;
        rhythmRows = rows;
        rhythmReady = true;
        if (!reportPreparing)
            return;
        reportPreparing = false;
        reportOpen = true;
        await InvokeAsync(StateHasChanged);
    }

    private async Task<bool> IndexLocalBreaks(EdfRecording source, List<EdfAnnotation> marks)
    {
        if (module is null || !source.HasAnnotations || source.AnnotationStride <= 0 || source.DataRecordCount <= 0)
            return false;

        var onsets = new double[source.DataRecordCount];
        Array.Fill(onsets, double.NaN);
        var stride = source.AnnotationStride;
        var recordsPerRead = Math.Max(1, (int)Math.Min(int.MaxValue, (2L * 1024 * 1024) / stride));
        var step = recordsPerRead * stride;
        var total = (long)source.DataRecordCount * stride;
        var origin = source.AnnotationOrigin;
        try
        {
            for (long offset = 0; offset < total; offset += step)
            {
                var count = Math.Min(step, total - offset);
                var bytes = await module.InvokeAsync<byte[]>("readFileRange", origin + offset, origin + offset + count);
                if (bytes is null || bytes.LongLength < count)
                    return false;
                source.CollectOnsets(origin + offset, bytes, onsets);
                source.CollectAnnotations(origin + offset, bytes, marks);
            }
        }
        catch (JSException)
        {
            return false;
        }
        catch (JSDisconnectedException)
        {
            return false;
        }

        for (var i = 0; i < onsets.Length; i++)
        {
            if (double.IsNaN(onsets[i]) || (i > 0 && onsets[i] + 1e-6 < onsets[i - 1]))
                return false;
        }

        source.InstallOnsets(onsets);
        return true;
    }

    private void ApplyIndexedMarks(List<EdfAnnotation> found)
    {
        probeMarks = found
            .Where(item => item.DurationSeconds is > 0 && !string.IsNullOrWhiteSpace(item.Text))
            .OrderBy(item => item.OnsetSeconds)
            .Select(item => new ProbeSpan
            {
                Start = item.OnsetSeconds,
                Seconds = item.DurationSeconds!.Value,
                Name = item.Text.Trim(),
            })
            .ToArray();
        protocolProbes = probeMarks
            .Select(item => new ProtocolProbe(item.Name, item.Start, item.Seconds))
            .ToArray();
        RequestProbeInk();
    }

    private async Task LoadLocalMarks(int generation)
    {
        var source = recording;
        if (source is null || module is null || !source.HasAnnotations || source.AnnotationStride <= 0)
            return;

        var found = new List<EdfAnnotation>();
        var stride = source.AnnotationStride;
        var recordsPerRead = Math.Max(1, (int)Math.Min(int.MaxValue, (2L * 1024 * 1024) / stride));
        var step = recordsPerRead * stride;
        var total = (long)source.DataRecordCount * stride;
        var origin = source.AnnotationOrigin;
        try
        {
            for (long offset = 0; offset < total; offset += step)
            {
                if (generation != loadGeneration || !ReferenceEquals(recording, source))
                    return;
                var count = Math.Min(step, total - offset);
                var bytes = await module.InvokeAsync<byte[]>("readFileRange", origin + offset, origin + offset + count);
                if (bytes is null || bytes.Length == 0)
                    continue;
                source.CollectAnnotations(origin + offset, bytes, found);
            }
        }
        catch (JSException)
        {
            return;
        }
        catch (JSDisconnectedException)
        {
            return;
        }

        if (generation != loadGeneration || !ReferenceEquals(recording, source))
            return;

        probeMarks = found
            .Where(item => item.DurationSeconds is > 0 && !string.IsNullOrWhiteSpace(item.Text))
            .OrderBy(item => item.OnsetSeconds)
            .Select(item => new ProbeSpan
            {
                Start = item.OnsetSeconds,
                Seconds = item.DurationSeconds!.Value,
                Name = item.Text.Trim(),
            })
            .ToArray();
        protocolProbes = probeMarks
            .Select(item => new ProtocolProbe(item.Name, item.Start, item.Seconds))
            .ToArray();
        try
        {
            scaleQueued = true;
            await InvokeAsync(StateHasChanged);
            RequestProbeInk();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (JSException)
        {
        }
    }

    private void RequestProbeInk()
    {
        if (probeMarks.Length == paintedProbes)
            return;
        _ = DrawCore(quiet: true);
    }

    private async Task PaintScale()
    {
        if (module is null || recording is null || string.IsNullOrEmpty(studyScale.Id))
            return;

        var visible = VisibleSeconds;
        await module.InvokeVoidAsync("drawStudyScale", studyScale, new DrawFrame
        {
            StartSeconds = viewStart,
            VisibleSeconds = visible,
            ViewSeconds = visible,
            ShownSeconds = viewStart,
            TotalSeconds = recording.RecordedSpanSeconds,
            Probes = probeMarks,
            Breaks = breakTimes,
        });
    }

    private void ReadProbeMarks()
    {
        if (recording is null)
        {
            probeMarks = [];
            protocolProbes = [];
            DropRhythm();
            return;
        }

        probeMarks = recording.ReadAnnotations()
            .Where(item => item.DurationSeconds is double span && span > 0 && !string.IsNullOrWhiteSpace(item.Text))
            .OrderBy(item => item.OnsetSeconds)
            .Select(item => new ProbeSpan
            {
                Start = item.OnsetSeconds,
                Seconds = item.DurationSeconds!.Value,
                Name = item.Text.Trim(),
            })
            .ToArray();
        protocolProbes = probeMarks
            .Select(item => new ProtocolProbe(item.Name, item.Start, item.Seconds))
            .ToArray();
    }

    private async Task<IReadOnlyList<ProbeRhythm>> MeasureRhythm(int generation)
    {
        await Task.Delay(1);
        if (generation != rhythmGeneration)
            return [];

        var source = recording;
        if (source is null || probeMarks.Length == 0)
            return [];

        var marks = probeMarks;
        var channels = new List<(int Index, double Rate, double Scale, RhythmRegion Region, RhythmSide Side)>();
        foreach (var signal in source.Signals)
        {
            if (signal.IsAnnotation || signal.SampleRateHz is not double rate || rate <= 0)
                continue;
            if (!RhythmMap.TryPlace(signal.Label, out var region, out var side))
                continue;
            if (PolyVoltage.MicrovoltsPerUnit(signal.Dimension) is not double scale)
                continue;
            channels.Add((signal.Index, rate, scale, region, side));
        }

        var rows = new List<ProbeRhythm>(marks.Length);
        var slice = Environment.TickCount64;
        foreach (var probe in marks)
        {
            var leads = new List<RhythmLead>();
            foreach (var channel in channels)
            {
                if (generation != rhythmGeneration)
                    return [];
                var samples = await ProbeSamples(source, channel.Index, probe.Start, probe.Seconds);
                PolyVoltage.ToMicrovolts(samples, channel.Scale);
                var powers = RhythmSpectrum.Measure(samples, channel.Rate);
                if (powers is BandPowers measured)
                    leads.Add(new RhythmLead(channel.Region, channel.Side, measured));
                if (Environment.TickCount64 - slice < 40)
                    continue;
                await Task.Delay(1);
                slice = Environment.TickCount64;
            }

            rows.Add(RhythmTables.Compose(probe.Name, leads));
        }

        return rows;
    }

    private sealed class ProbeSpan
    {
        public double Start { get; set; }
        public double Seconds { get; set; }
        public string Name { get; set; } = "";
    }

    private sealed class DrawFrame
    {
        public double UvPerMm { get; set; }
        public double PxPerMm { get; set; }
        public double PitchPx { get; set; }
        public double StartSeconds { get; set; }
        public double VisibleSeconds { get; set; }
        public double ViewSeconds { get; set; }
        public double ShownSeconds { get; set; }
        public int StripPixels { get; set; }
        public double TraceHeight { get; set; }
        public int Count { get; set; }
        public ChannelPayload[] Channels { get; set; } = [];
        public MarkPayload? Mark { get; set; }
        public ProbeSpan[] Probes { get; set; } = [];
        public int ProbeLanePx { get; set; }
        public double TotalSeconds { get; set; }
        public double CaliperUv { get; set; }
        public double MmPerSec { get; set; }
        public double SheetSeconds { get; set; }
        public NotePayload[] Notes { get; set; } = [];
        public double[] Breaks { get; set; } = [];
    }

    private sealed class NotePayload
    {
        public double Start { get; set; }
        public double End { get; set; }
        public int Channel { get; set; } = -1;
        public string Name { get; set; } = "";
        public bool Circle { get; set; }
        public double Amplitude { get; set; }
        public double Top { get; set; }
        public double Bottom { get; set; }
    }

    private sealed class TapeNote
    {
        public double Start { get; set; }
        public double End { get; set; }
        public string Lead { get; set; } = "";
        public string Name { get; set; } = "";
        public bool Circle { get; set; }
        public double Amplitude { get; set; }
        public double Top { get; set; }
        public double Bottom { get; set; }
    }

    private readonly record struct GlanceHit(WaveAt? Wave, double Origin, AxisSpan? Axis);

    private sealed class CrossPayload
    {
        public int Channel { get; set; }
        public double StartSeconds { get; set; }
        public double EndSeconds { get; set; }
    }

    private sealed class MarkPayload
    {
        public double StartSeconds { get; set; }
        public double EndSeconds { get; set; }
        public int Channel { get; set; }
        public string? Text { get; set; }
        public double Top { get; set; }
        public double Bottom { get; set; }
    }

    private sealed class WaveChunk
    {
        public double Origin { get; set; }
        public double Span { get; set; }
        public Dictionary<string, ChannelPayload> Leads { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class PageOrder
    {
        public string Source { get; set; } = "";
        public string StudyId { get; set; } = "";
        public double ReadStart { get; set; }
        public double ReadSeconds { get; set; }
        public double Origin { get; set; }
        public double Span { get; set; }
        public int Columns { get; set; }
        public long ByteFrom { get; set; }
        public long ByteTo { get; set; }
        public long DataOrigin { get; set; }
        public long RecordBytes { get; set; }
        public double RecordSeconds { get; set; }
        public int BytesPerSample { get; set; }
        public int Records { get; set; }
        public int RecordIndex { get; set; }
        public double[] Onsets { get; set; } = [];
        public PageSignal[] Signals { get; set; } = [];
        public PageLead[] Leads { get; set; } = [];
    }

    private sealed class PageSignal
    {
        public int Index { get; set; }
        public int Offset { get; set; }
        public int SamplesPerRecord { get; set; }
        public double Rate { get; set; }
        public double DigitalMin { get; set; }
        public double DigitalSpan { get; set; }
        public double PhysicalMin { get; set; }
        public double PhysicalSpan { get; set; }
    }

    private sealed class PageLead
    {
        public int A { get; set; }
        public int B { get; set; }
        public double Rate { get; set; }
        public double Units { get; set; }
        public bool Clip { get; set; }
        public string Color { get; set; } = "";
        public double Factor { get; set; }
        public double[][] Stages { get; set; } = [];
    }

    private sealed class PaintMeta
    {
        public double Units { get; set; }
        public bool Clip { get; set; }
        public string Color { get; set; } = "";
    }

    private sealed class ChannelPayload
    {
        public double?[] Lower { get; set; } = [];
        public double?[] Upper { get; set; } = [];
    }

    private static bool IsPoly(TraceLead lead) => PolyLead.IsNamed(lead.Label);

    private string LeadTitle(TraceLead lead)
    {
        var pulse = PulseText(lead);
        var name = lead.Label.Trim();
        return pulse is null ? name : name + " · " + pulse;
    }

    private string? PulseText(TraceLead lead)
    {
        if (recording is null || !PolyLead.CountsPulse(lead.Label))
            return null;

        var seconds = Math.Clamp(Math.Max(VisibleSeconds, 15), 0, Math.Max(0, recording.RecordedSpanSeconds - viewStart));
        if (seconds < 2 || !BytesReady(viewStart, seconds))
            return null;

        var samples = Curve(lead.Grid1, viewStart, seconds);
        var bpm = PolyLead.IsEcg(lead.Label)
            ? PulseRate.FromEcg(samples, lead.SampleRateHz)
            : PulseRate.BeatsPerMinute(samples, lead.SampleRateHz);
        return bpm is int rate ? rate.ToString(russian) + " уд/мин" : null;
    }

    private string PolyUnit(TraceLead lead) =>
        PolyVoltage.MicrovoltsPerUnit(SignalOf(lead)?.Dimension) is not null
            ? "мкВ/мм"
            : FileUnit(lead);

    private string FileUnit(TraceLead lead)
    {
        var dimension = SignalOf(lead)?.Dimension.Trim() ?? "";
        return dimension.Length == 0 ? "ед./мм" : dimension + "/мм";
    }

    private double VoltageFactor(TraceLead lead) =>
        PolyVoltage.MicrovoltsPerUnit(SignalOf(lead)?.Dimension) ?? 1;

    private double PolyUnits(TraceLead lead)
    {
        if (polyUnits.TryGetValue(lead.Key, out var chosen))
            return chosen;

        return AutoPolyUnits(lead);
    }

    private double AutoPolyUnits(TraceLead lead)
    {
        if (!polySwing.TryGetValue(lead.Key, out var swing))
        {
            var measured = MeasurePolySwing(lead);
            if (measured < 0)
                return FitOf(lead);
            swing = measured;
            polySwing[lead.Key] = swing;
        }

        var fit = swing > 0
            ? PolyScale.ForSwing(swing, pitchPx, PixelsPerMillimetre)
            : FitOf(lead);
        return PolyScale.AtLeast(fit, PolyScale.Steps(fit));
    }

    private double MeasurePolySwing(TraceLead lead)
    {
        if (recording is null)
            return 0;

        var span = recording.RecordedSpanSeconds;
        if (span <= 0)
            return 0;

        var seconds = Math.Min(span, 120);
        var start = Math.Max(0, span * 0.5 - seconds / 2);
        seconds = Math.Min(seconds, span - start);
        if (seconds < 0.5)
            return 0;
        if (!BytesReady(start, seconds))
            return -1;

        var samples = Curve(lead.Grid1, start, seconds);
        PolyVoltage.ToMicrovolts(samples, VoltageFactor(lead));
        if (PolyLead.RoundsForDisplay(lead.Label))
            DisplayFilterEngine.Apply(samples, lead.SampleRateHz, new DisplayFilter(null, PolyLead.PulseDisplayLowPassHz, null));

        return PolyScale.Swing(samples);
    }

    private double[] PolyOptions(TraceLead lead)
    {
        var auto = AutoPolyUnits(lead);
        var steps = PolyScale.Steps(auto).ToList();
        if (!steps.Contains(auto))
        {
            steps.Add(auto);
            steps.Sort();
        }

        if (polyUnits.TryGetValue(lead.Key, out var chosen) && !steps.Contains(chosen))
        {
            steps.Add(chosen);
            steps.Sort();
        }

        return steps.ToArray();
    }

    private double FitOf(TraceLead lead)
    {
        var signal = SignalOf(lead);
        var factor = VoltageFactor(lead);
        var min = (signal?.PhysicalMin ?? -1) * factor;
        var max = (signal?.PhysicalMax ?? 1) * factor;
        return PolyScale.Fit(min, max, pitchPx, PixelsPerMillimetre);
    }

    private EdfSignal? SignalOf(TraceLead lead) =>
        recording is null || lead.Grid1 < 0 || lead.Grid1 >= recording.Signals.Count
            ? null
            : recording.Signals[lead.Grid1];

    private async Task ToggleAeeg()
    {
        if (aeegBusy)
            return;

        if (aeegOn)
        {
            aeegOn = false;
            aeegPinned = false;
            aeegHover = false;
            aeegPainted = "";
            return;
        }

        if (AeegSignals.Count == 0)
        {
            ShowAeegNote("Для аЭЭГ нет каналов ЭЭГ. Нужна частота дискретизации выше полосы 2–15 Гц.");
            return;
        }

        aeegOn = true;
        if (aeegSeries is null)
        {
            ShowAeegNote("Выполняется подсчёт сигнала аЭЭГ. Это займёт время.", 0);
            await ComputeAeeg();
            if (!aeegOn || aeegSeries is not { Count: > 0 })
                return;
        }

        ShowAeegNote("Сигнал аЭЭГ посчитан. Чтобы его вызвать, воспользуйтесь кнопкой внизу.");
        aeegPainted = "";
        aeegPaintPending = true;
    }

    private void ToggleAeegPin()
    {
        aeegPinned = !aeegPinned;
        aeegHoverTicket++;
        aeegHover = false;
    }

    private void AeegEnter()
    {
        aeegHoverTicket++;
        aeegHover = true;
    }

    private async Task AeegLeave()
    {
        var ticket = ++aeegHoverTicket;
        await Task.Delay(220);
        if (ticket == aeegHoverTicket)
            aeegHover = false;
    }

    private void ShowAeegNote(string text, int milliseconds = 5000)
    {
        var ticket = ++aeegNoteTicket;
        aeegNote = text;
        StateHasChanged();
        if (milliseconds <= 0)
            return;

        _ = HideAeegNote(ticket, milliseconds);
    }

    private async Task HideAeegNote(int ticket, int milliseconds)
    {
        await Task.Delay(milliseconds);
        if (ticket != aeegNoteTicket)
            return;
        aeegNote = null;
        await InvokeAsync(StateHasChanged);
    }

    private async Task MarkAeeg(PointerEventArgs args)
    {
        if (recording is null || module is null || string.IsNullOrEmpty(aeegPaper.Id))
            return;

        var span = recording.RecordedSpanSeconds;
        var width = await module.InvokeAsync<int>("width", aeegPaper);
        if (span <= 0 || width < 1)
            return;

        var time = Math.Clamp(args.OffsetX / width * span, 0, Math.Max(0, span - 0.001));
        viewStart = Clamp(time - VisibleSeconds / 2);
        _ = module.InvokeVoidAsync("seekVideo", viewStart);
        redrawQueued = true;
    }

    private async Task<double[]> ProbeSamples(EdfRecording source, int index, double start, double seconds)
    {
        if (!windowed || string.IsNullOrEmpty(StudyId))
            return source.ReadPhysical(index, start, seconds).Samples;
        if (pane is not null && pane.Covers(start, seconds))
            return pane.Read(index, start, seconds);

        var taken = await Door.StudySamples(StudyId, Math.Max(0, start), Math.Max(0.05, seconds));
        return taken?.Read(index, start, seconds) ?? [];
    }

    private async Task<BandSample[]> AeegWindow(EdfRecording source, int index, double rate, int ticket)
    {
        var span = source.RecordedSpanSeconds;
        var bins = new BandSample[AmplitudeIntegrated.BinCount(span)];
        Array.Fill(bins, BandSample.Empty);
        const double chunk = 120;
        const double pad = 8;
        for (var origin = 0.0; origin < span; origin += chunk)
        {
            if (ticket != aeegTicket || string.IsNullOrEmpty(StudyId))
                return bins;

            var keepEnd = Math.Min(span, origin + chunk);
            var readStart = Math.Max(0, origin - pad);
            var readEnd = Math.Min(span, keepEnd + pad);
            var taken = await Door.StudySamples(StudyId, readStart, Math.Max(0.05, readEnd - readStart));
            if (taken is null)
                continue;
            var samples = taken.Read(index, readStart, readEnd - readStart);
            if (samples.Length < 8)
                continue;
            DisplayFilterEngine.Apply(samples, rate, new DisplayFilter(AmplitudeIntegrated.HighPassHz, AmplitudeIntegrated.LowPassHz, null));
            AmplitudeIntegrated.WriteBins(samples, rate, readStart, bins, origin, keepEnd);
        }

        return bins;
    }

    private async Task<BandSample[]> LocalAeeg(EdfRecording source, int index, double rate, int ticket)
    {
        var span = source.RecordedSpanSeconds;
        var bins = new BandSample[AmplitudeIntegrated.BinCount(span)];
        Array.Fill(bins, BandSample.Empty);
        const double chunk = 120;
        const double pad = 8;
        for (var origin = 0.0; origin < span; origin += chunk)
        {
            if (ticket != aeegTicket)
                return bins;

            var keepEnd = Math.Min(span, origin + chunk);
            var readStart = Math.Max(0, origin - pad);
            var readEnd = Math.Min(span, keepEnd + pad);
            if (!await InstallLocal(readStart, Math.Max(0.05, readEnd - readStart)))
                continue;
            var samples = source.ReadPhysical(index, readStart, readEnd - readStart).Samples;
            if (samples.Length < 8)
                continue;
            DisplayFilterEngine.Apply(samples, rate, new DisplayFilter(AmplitudeIntegrated.HighPassHz, AmplitudeIntegrated.LowPassHz, null));
            AmplitudeIntegrated.WriteBins(samples, rate, readStart, bins, origin, keepEnd);
        }

        return bins;
    }

    private async Task ComputeAeeg()
    {
        var ticket = ++aeegTicket;
        var source = recording;
        if (source is null)
            return;

        aeegBusy = true;
        await InvokeAsync(StateHasChanged);
        try
        {
            await SetBusy(true);
            await LetPaint();
            if (held is DownloadHold download)
                await download.File.WaitAsync(download.File.Length);
            var list = new List<AeegSeries>();
            foreach (var signal in source.Signals)
            {
                if (ticket != aeegTicket || recording != source)
                    return;
                if (signal.IsAnnotation || signal.SampleRateHz is not double rate || rate <= 0)
                    continue;
                if (PolyLead.IsNamed(signal.Label) || !AmplitudeIntegrated.BandFits(rate))
                    continue;

                if (windowed && held is LocalSlice)
                {
                    var localBins = await LocalAeeg(source, signal.Index, rate, ticket);
                    if (ticket != aeegTicket || recording != source)
                        return;
                    list.Add(new AeegSeries(signal.Index, signal.Label.Trim(), localBins));
                    await LetPaint();
                    continue;
                }

                if (windowed)
                {
                    var windowBins = await AeegWindow(source, signal.Index, rate, ticket);
                    if (ticket != aeegTicket || recording != source)
                        return;
                    list.Add(new AeegSeries(signal.Index, signal.Label.Trim(), windowBins));
                    await LetPaint();
                    continue;
                }

                var bins = AmplitudeIntegrated.MeasureChunks(
                    source.RecordedSpanSeconds,
                    rate,
                    (start, seconds) => source.ReadPhysical(signal.Index, start, seconds).Samples);
                list.Add(new AeegSeries(signal.Index, signal.Label.Trim(), bins));
                await LetPaint();
            }

            if (ticket == aeegTicket && ReferenceEquals(recording, source))
            {
                aeegSeries = list;
                aeegVersion++;
            }
        }
        catch (Exception)
        {
            if (ticket == aeegTicket)
            {
                aeegOn = false;
                aeegSeries = null;
                ShowAeegNote("аЭЭГ не посчиталась.");
            }
        }
        finally
        {
            if (ticket == aeegTicket)
            {
                aeegBusy = false;
                await SetBusy(false);
            }
        }
    }

    private async Task LetPaint()
    {
        if (module is null)
            await Task.Yield();
        else
            await module.InvokeVoidAsync("letPaint");
    }

    private async Task PaintAeeg()
    {
        if (!AeegReady || module is null || recording is null || aeegSeries is null || string.IsNullOrEmpty(aeegCanvas.Id) || string.IsNullOrEmpty(aeegPaper.Id))
            return;

        var rows = aeegSeries
            .Where(row => !hiddenChannels.Contains("s" + row.Index))
            .ToArray();
        if (rows.Length == 0)
            return;

        var span = recording.RecordedSpanSeconds;
        if (span <= 0)
            return;

        var width = await module.InvokeAsync<int>("width", aeegPaper);
        if (width < 40)
            return;

        var key = $"{aeegVersion}|{width}|{string.Join(",", rows.Select(row => row.Index))}|{probeMarks.Length}";
        if (key == aeegPainted)
            return;
        aeegPainted = key;

        var columns = width;
        var common = AmplitudeIntegrated.Common(rows.Select(row => row.Bins).ToArray());
        var scale = AmplitudeIntegrated.Fit(common);
        var lowerUv = new double[columns];
        var upperUv = new double[columns];
        AmplitudeIntegrated.Columns(common, lowerUv, upperUv);
        var lower = new double[columns];
        var upper = new double[columns];
        for (var x = 0; x < columns; x++)
        {
            if (double.IsNaN(lowerUv[x]) || double.IsNaN(upperUv[x]))
            {
                lower[x] = -1;
                upper[x] = -1;
            }
            else
            {
                lower[x] = AmplitudeIntegrated.Place(lowerUv[x], scale);
                upper[x] = AmplitudeIntegrated.Place(upperUv[x], scale);
            }
        }

        var channels = new[] { new IntegratedBand { Lower = lower, Upper = upper } };

        var marks = AmplitudeIntegrated.MarkMicrovolts
            .Where(mark => mark >= scale.Floor && mark <= scale.Ceiling)
            .ToArray();
        var frame = new IntegratedFrame
        {
            PitchPx = AeegBandPx,
            Count = 1,
            TraceHeight = AeegBandPx,
            StartSeconds = 0,
            VisibleSeconds = span,
            HasCursor = false,
            CursorSeconds = 0,
            MarkPlace = marks.Select(mark => AmplitudeIntegrated.Place(mark, scale)).ToArray(),
            MarkText = marks.Select(value => value.ToString("0", invariant)).ToArray(),
            Channels = channels,
            Probes = probeMarks,
            ProbeLanePx = ProbeLanePx,
        };
        await module.InvokeVoidAsync("drawIntegrated", aeegCanvas, frame);
    }

    private readonly record struct TraceLead(string Key, string Label, double SampleRateHz, int Grid1, int Grid2);

    private sealed class AeegSeries(int index, string label, BandSample[] bins)
    {
        public int Index { get; } = index;
        public string Label { get; } = label;
        public BandSample[] Bins { get; } = bins;
    }

    private sealed class IntegratedFrame
    {
        public double PitchPx { get; set; }
        public int Count { get; set; }
        public double TraceHeight { get; set; }
        public double StartSeconds { get; set; }
        public double VisibleSeconds { get; set; }
        public bool HasCursor { get; set; }
        public double CursorSeconds { get; set; }
        public double[] MarkPlace { get; set; } = [];
        public string[] MarkText { get; set; } = [];
        public IntegratedBand[] Channels { get; set; } = [];
        public ProbeSpan[] Probes { get; set; } = [];
        public int ProbeLanePx { get; set; }
    }

    private sealed class IntegratedBand
    {
        public double[] Lower { get; set; } = [];
        public double[] Upper { get; set; } = [];
    }

    private sealed class LabelSpot
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double MaxHeight { get; set; }
    }
}
