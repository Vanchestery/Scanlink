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
    private string? conclusionMessage;
    private bool conclusionSent;
    private string studyClientName = "";
    private string studySenderName = "";

    private IJSObjectReference? module;
    private DotNetObjectReference<Viewer>? resizeRef;
    private ElementReference stage;
    private ElementReference paper;
    private ElementReference canvas;
    private ElementReference timebar;
    private ElementReference rulerCanvas;
    private ElementReference videoPanel;
    private bool videoOpen;
    private bool videoAsk;
    private bool videoCanAsk;
    private int? videoMode;
    private int videoGeneration;
    private double? videoSeconds;
    private string videoNote = "";
    private string videoAskText = "";
    private const int AlignStart = 0;
    private const int AlignEnd = 1;
    private const int AlignMiddle = 2;
    private bool playing;
    private int playGeneration;
    private double playOriginEeg;
    private long playOriginMs;
    private string? watchedPaperId;
    private EdfRecording? recording;
    private MemoryStream? held;
    private string? fileName;
    private string? error;
    private bool loading;
    private bool redrawQueued;
    private bool drawing;
    private bool drawAgain;
    private bool rulerOn;
    private bool rulerDrag;
    private bool reportOpen;
    private readonly HashSet<string> hiddenChannels = [];
    private string montage = Montage.Monopolar;
    private ReportDraft reportDraft = new();
    private int paperWidth = 800;
    private int stageHeight;
    private double pitchPx = ChannelPitch.Comfortable;
    private double viewStart;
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
    private long breathedAt;

    private bool NoWaves => recording is null || !Waves.Any();

    private bool ShowPaper => !loading && Shown.Any();

    private bool AllShown => Leads.Count > 0 && hiddenChannels.Count == 0;

    private bool notchSkipped =>
        notchHz is double hz && Waves.Any(signal => signal.SampleRateHz is double rate && hz >= rate * 0.45);

    private IEnumerable<EdfSignal> Waves =>
        recording?.Signals.Where(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0) ?? [];

    private IReadOnlyList<TraceLead> Leads
    {
        get
        {
            if (recording is null)
                return [];
            if (montage == Montage.Monopolar)
            {
                return Waves
                    .Select(signal => new TraceLead("s" + signal.Index, signal.Label, signal.SampleRateHz!.Value, signal.Index, -1))
                    .ToArray();
            }

            return Montage.Resolve(
                    montage,
                    Waves.Select(signal => new NamedChannel(signal.Index, signal.Label, signal.SampleRateHz!.Value)).ToArray())
                .Select(pair => new TraceLead(pair.Label, pair.Label, pair.SampleRateHz, pair.Grid1, pair.Grid2))
                .ToArray();
        }
    }

    private IEnumerable<TraceLead> Shown => Leads.Where(lead => !hiddenChannels.Contains(lead.Key));

    private string MontageNote
    {
        get
        {
            var scheme = Montage.Pairs(montage);
            if (scheme.Count == 0 || Leads.Count == scheme.Count)
                return "";
            return $"В файле нашлись {Leads.Count} из {scheme.Count} пар. Остальные электроды в записи не названы.";
        }
    }

    private double VisibleSeconds =>
        paperWidth < 40 ? 10 : paperWidth / PixelsPerMillimetre / mmPerSec;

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

    private string LabelStyle =>
        $"height:{pitchPx.ToString("0", invariant)}px;font-size:{(pitchPx >= 20 ? 13 : pitchPx >= 14 ? 11 : 9).ToString(invariant)}px";

    private string Summary
    {
        get
        {
            if (recording is null)
                return "файл никуда не уходит";
            var rate = Waves.Select(signal => signal.SampleRateHz).FirstOrDefault();
            var rateText = rate is null ? "" : $" · {rate:0} Гц";
            var total = Leads.Count;
            var visible = Shown.Count();
            var unit = montage == Montage.Monopolar ? "кан." : "пар";
            var countText = visible == total ? $"{total} {unit}" : $"{visible} из {total} {unit}";
            return $"{recording.Kind} · {FormatClock(recording.RecordedSpanSeconds)} · {countText}{rateText}";
        }
    }

    private string WindowLabel =>
        recording is null
            ? ""
            : $"{FormatClock(viewStart)} – {FormatClock(viewStart + VisibleSeconds)} / {FormatClock(recording.RecordedSpanSeconds)}";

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
        if (firstRender)
        {
            module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js");
            resizeRef = DotNetObjectReference.Create(this);
            await module.InvokeVoidAsync("bindVideo", videoPanel, resizeRef);
        }

        if (module is null || resizeRef is null || string.IsNullOrEmpty(paper.Id))
            return;

        if (watchedPaperId != paper.Id)
        {
            watchedPaperId = paper.Id;
            await module.InvokeVoidAsync("watch", paper, resizeRef);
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
        error = null;
        conclusionMessage = null;
        await InvokeAsync(StateHasChanged);
        try
        {
            var bytes = await Door.StudyFile(id);
            if (generation != loadGeneration)
                return;
            if (bytes is null)
            {
                error = "Файл запроса не открылся.";
                return;
            }

            var list = await Door.Studies();
            var card = list.FirstOrDefault(item => item.Id == id);
            if (generation != loadGeneration)
                return;
            conclusion = card?.Conclusion ?? "";
            conclusionSent = card?.Conclusion is not null;
            studyClientName = card?.ClientName ?? "";
            studySenderName = card?.SenderName ?? "";
            var buffer = new MemoryStream(bytes);
            try
            {
                buffer.Position = 0;
                var opened = EdfReader.Open(buffer);
                Swap(opened, buffer, card?.FileName ?? "запрос.edf");
            }
            catch (Exception exception)
            {
                buffer.Dispose();
                error = exception.Message;
            }
        }
        finally
        {
            if (generation == loadGeneration)
            {
                loading = false;
                redrawQueued = recording is not null;
            }
        }
    }

    private async Task SendConclusion()
    {
        if (string.IsNullOrEmpty(StudyId))
            return;
        conclusionMessage = null;
        var fault = await Door.SendConclusion(StudyId, conclusion);
        if (fault is null)
        {
            conclusionSent = true;
            return;
        }

        conclusionMessage = fault switch
        {
            "text" => "Напишите заключение.",
            "closed" => "Заключение уже отправлено.",
            "price" => "Сначала запишите цену в запросах: длина вне прайса.",
            "offline" => "Нет связи с дверью.",
            _ => "Заключение не отправилось.",
        };
        if (fault == "closed")
            conclusionSent = true;
    }

    private async Task ShowVideo()
    {
        videoOpen = true;
        if (module is not null)
            await module.InvokeVoidAsync("seekVideo", Clamp(viewStart));
    }

    private void HideVideo() => videoOpen = false;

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
        if (StudyId is not null)
            await OnLeaveStudy.InvokeAsync();
        var file = args.File;
        if (file.Size > MaxBytes)
        {
            error = "Файл больше 256 МБ. Для такого размера нужно читать его кусками с диска, а браузер отдаёт файл целиком.";
            return;
        }

        loading = true;
        error = null;
        await InvokeAsync(StateHasChanged);
        try
        {
            var buffer = new MemoryStream(capacity: (int)Math.Min(file.Size, int.MaxValue));
            await using (var input = file.OpenReadStream(MaxBytes))
                await input.CopyToAsync(buffer);
            buffer.Position = 0;
            var opened = EdfReader.Open(buffer);
            Swap(opened, buffer, file.Name);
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

    private async Task OpenExample()
    {
        loadGeneration++;
        studyClientName = "";
        studySenderName = "";
        if (StudyId is not null)
            await OnLeaveStudy.InvokeAsync();
        error = null;
        var bytes = DemoEdf.Create();
        var buffer = new MemoryStream(bytes);
        var opened = EdfReader.Open(buffer);
        Swap(opened, buffer, "пример, 8 с");
        redrawQueued = true;
    }

    private async Task OnUv(ChangeEventArgs args)
    {
        uvPerMm = double.Parse(args.Value?.ToString() ?? "7", invariant);
        await DrawCore();
    }

    private async Task OnSpeed(ChangeEventArgs args)
    {
        mmPerSec = double.Parse(args.Value?.ToString() ?? "30", invariant);
        viewStart = Clamp(viewStart);
        await DrawCore();
    }

    private async Task OnHighPass(ChangeEventArgs args)
    {
        highPass = ParseOptional(args.Value);
        await DrawCore();
    }

    private async Task OnLowPass(ChangeEventArgs args)
    {
        lowPass = ParseOptional(args.Value);
        await DrawCore();
    }

    private async Task OnMontage(ChangeEventArgs args)
    {
        montage = args.Value?.ToString() is Montage.Longitudinal or Montage.Transverse
            ? args.Value.ToString()!
            : Montage.Monopolar;
        hiddenChannels.Clear();
        ClearMark();
        await DrawCore();
    }

    private async Task OnNotch(ChangeEventArgs args)
    {
        var parsed = ParseOptional(args.Value);
        notchHz = parsed is 50 or 60 ? parsed : null;
        await DrawCore();
    }

    private async Task Slide(ChangeEventArgs args)
    {
        if (!double.TryParse(args.Value?.ToString(), NumberStyles.Float, invariant, out var value))
            return;
        await StopPlayback();
        viewStart = Clamp(value);
        await DrawCore();
    }

    private async Task TogglePlayback()
    {
        if (playing)
            await StopPlayback();
        else
            await StartPlayback();
    }

    private Task StartPlayback()
    {
        if (playing || recording is null || module is null)
            return Task.CompletedTask;
        if (viewStart >= MaxStart - 0.02)
            viewStart = 0;
        playing = true;
        var generation = ++playGeneration;
        playOriginEeg = viewStart;
        playOriginMs = Environment.TickCount64;
        _ = RunPlayback(generation);
        return InvokeAsync(StateHasChanged);
    }

    private async Task RunPlayback(int generation)
    {
        if (module is not null)
            await module.InvokeVoidAsync("playVideo");
        while (playing && generation == playGeneration && recording is not null)
        {
            var elapsed = (Environment.TickCount64 - playOriginMs) / 1000d;
            var next = playOriginEeg + elapsed;
            if (next >= MaxStart)
            {
                viewStart = MaxStart;
                await DrawCore(quiet: true);
                await StopPlayback();
                return;
            }

            viewStart = Clamp(next);
            await DrawCore(quiet: true);
            while (drawing && playing && generation == playGeneration)
                await Task.Delay(20);
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task StopPlayback()
    {
        var was = playing;
        playing = false;
        playGeneration++;
        if (was && module is not null)
            await module.InvokeVoidAsync("pauseVideo");
        if (was)
            await InvokeAsync(StateHasChanged);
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

    private async Task ToggleRuler()
    {
        rulerOn = !rulerOn;
        if (rulerOn)
            return;
        ClearMark();
        await DrawCore();
    }

    private void OpenReport()
    {
        if (string.IsNullOrWhiteSpace(reportDraft.PatientName) && !string.IsNullOrWhiteSpace(studyClientName))
            reportDraft.PatientName = studyClientName;
        reportOpen = true;
    }

    private void CloseReport() => reportOpen = false;

    private async Task Print()
    {
        if (module is null)
            return;
        await module.InvokeVoidAsync("printPage");
    }

    private async Task PointerDown(PointerEventArgs args)
    {
        await StopPlayback();
        if (recording is null || module is null)
            return;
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
        if (rulerDrag)
        {
            markEnd = TimeAt(args.OffsetX);
            markText = Math.Abs(markEnd.Value - markStart!.Value).ToString("0.00", russian) + " с";
            await ShowMark();
            return;
        }

        if (panOriginX is null)
            return;
        var secondsPerPixel = 1 / (PixelsPerMillimetre * mmPerSec);
        viewStart = Clamp(panOriginStart - (args.ClientX - panOriginX.Value) * secondsPerPixel);
        await DrawCore();
    }

    private async Task PointerUp(PointerEventArgs args)
    {
        if (rulerDrag)
        {
            rulerDrag = false;
            markEnd = TimeAt(args.OffsetX);
            await FinishMark();
            return;
        }

        panOriginX = null;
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
            }
            : null;

    private async Task MeasureAndDraw()
    {
        if (module is null || string.IsNullOrEmpty(paper.Id))
            return;
        var changed = await ReadViewport();
        viewStart = Clamp(viewStart);
        await DrawCore();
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
        if (module is not null && recording is not null)
            await module.InvokeVoidAsync("seekVideo", Clamp(viewStart));

        if (drawing)
        {
            drawAgain = true;
            return;
        }

        drawing = true;
        if (!quiet)
            await SetBusy(true);
        await Breathe(force: true);
        try
        {
            do
            {
                drawAgain = false;
                await DrawOnce();
            }
            while (drawAgain);
        }
        finally
        {
            drawing = false;
            if (!quiet)
                await SetBusy(false);
        }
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

    private async Task DrawOnce()
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id) || paperWidth < 40)
            return;

        var filter = new DisplayFilter(highPass, lowPass, notchHz);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var visible = VisibleSeconds;
        var start = Clamp(viewStart);
        var waves = Shown.ToArray();
        if (waves.Length == 0)
            return;

        var frame = new DrawFrame
        {
            UvPerMm = uvPerMm,
            PxPerMm = PixelsPerMillimetre,
            PitchPx = pitchPx,
            StartSeconds = start,
            VisibleSeconds = visible,
            Count = waves.Length,
        };
        await module.InvokeVoidAsync("beginDraft", canvas, frame);
        var open = true;
        try
        {
            for (var i = 0; i < waves.Length; i++)
            {
                var channel = RasterLead(waves[i], filter, pad, start, visible);
                await module.InvokeVoidAsync("draftChannel", i, channel.Lower, channel.Upper);
                await Breathe();
            }

            if (!string.IsNullOrEmpty(stage.Id) && !string.IsNullOrEmpty(timebar.Id))
            {
                var gutter = await module.InvokeAsync<int>("scrollbar", stage);
                await module.InvokeVoidAsync("padRight", timebar, gutter);
            }

            await module.InvokeVoidAsync("commitDraft", canvas, CurrentMark());
            open = false;
            if (!string.IsNullOrEmpty(rulerCanvas.Id))
                await module.InvokeVoidAsync("drawRuler", rulerCanvas, frame);
        }
        finally
        {
            if (open)
                await module.InvokeVoidAsync("cancelDraft");
        }
    }

    private ChannelPayload RasterLead(TraceLead lead, DisplayFilter filter, double pad, double start, double visible)
    {
        var rate = lead.SampleRateHz;
        var readStart = Math.Max(0, start - pad);
        var readEnd = Math.Min(recording!.RecordedSpanSeconds, start + visible + pad);
        if (readEnd - readStart < 1e-6)
            return Blank(paperWidth);

        var samples = ReadLead(lead, filter, readStart, readEnd - readStart);
        var from = (int)Math.Round((start - readStart) * rate, MidpointRounding.AwayFromZero);
        var count = (int)Math.Round(visible * rate, MidpointRounding.AwayFromZero);
        from = Math.Clamp(from, 0, samples.Length);
        count = Math.Clamp(count, 0, samples.Length - from);
        var expected = Math.Max(count, (int)Math.Round(visible * rate, MidpointRounding.AwayFromZero));
        var slice = new double[expected];
        Array.Fill(slice, double.NaN);
        if (count > 0)
            Array.Copy(samples, from, slice, 0, Math.Min(count, expected));
        var raster = TraceRaster.Decimate(slice, paperWidth);
        return new ChannelPayload
        {
            Lower = Box(raster.Lower),
            Upper = Box(raster.Upper),
        };
    }

    private void Swap(EdfRecording opened, MemoryStream buffer, string name)
    {
        recording?.Dispose();
        held?.Dispose();
        recording = opened;
        held = buffer;
        fileName = name;
        viewStart = 0;
        playing = false;
        playGeneration++;
        if (videoSeconds is not null)
        {
            videoMode = null;
            _ = RealignAfterSwap();
        }

        reportOpen = false;
        reportDraft = new ReportDraft();
        hiddenChannels.Clear();
        montage = Montage.Monopolar;
        ClearMark();
    }

    private double[] ReadLead(TraceLead lead, DisplayFilter filter, double start, double seconds)
    {
        var samples = recording!.ReadPhysical(lead.Grid1, start, seconds).Samples;
        if (lead.Grid2 >= 0)
        {
            var other = recording.ReadPhysical(lead.Grid2, start, seconds).Samples;
            Montage.Subtract(samples, other);
        }

        if (filter.HighPassHz is not null || filter.LowPassHz is not null || filter.NotchHz is not null)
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

    private static string FormatClock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds, MidpointRounding.AwayFromZero));
        return $"{whole / 60}:{whole % 60:00}";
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
                await module.InvokeVoidAsync("closeVideo");
            }
            catch (JSException)
            {
            }

            await module.DisposeAsync();
        }

        resizeRef?.Dispose();
    }

    private sealed class DrawFrame
    {
        public double UvPerMm { get; set; }
        public double PxPerMm { get; set; }
        public double PitchPx { get; set; }
        public double StartSeconds { get; set; }
        public double VisibleSeconds { get; set; }
        public int Count { get; set; }
        public ChannelPayload[] Channels { get; set; } = [];
        public MarkPayload? Mark { get; set; }
    }

    private sealed class MarkPayload
    {
        public double StartSeconds { get; set; }
        public double EndSeconds { get; set; }
        public int Channel { get; set; }
        public string? Text { get; set; }
    }

    private sealed class ChannelPayload
    {
        public double?[] Lower { get; set; } = [];
        public double?[] Upper { get; set; } = [];
    }

    private readonly record struct TraceLead(string Key, string Label, double SampleRateHz, int Grid1, int Grid2);
}
