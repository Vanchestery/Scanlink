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
    private static readonly double[] LowPassOptions = [15, 30, 35, 40, 50, 70, 100];
    private static readonly double[] CaliperChoices = [5, 10, 20, 50, 100, 200, 500, 1000];

    private readonly CultureInfo invariant = CultureInfo.InvariantCulture;
    private readonly CultureInfo russian = CultureInfo.GetCultureInfo("ru-RU");

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    private IJSObjectReference? module;
    private DotNetObjectReference<Viewer>? resizeRef;
    private ElementReference stage;
    private ElementReference paper;
    private ElementReference canvas;
    private ElementReference timebar;
    private ElementReference rulerCanvas;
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
    private readonly HashSet<int> hiddenChannels = [];
    private ReportDraft reportDraft = new();
    private int paperWidth = 800;
    private int stageHeight;
    private double pitchPx = ChannelPitch.Comfortable;
    private double viewStart;
    private double uvPerMm = 7;
    private double mmPerSec = 30;
    private double? highPass = 0.7;
    private double? lowPass = 35;
    private bool notch = true;
    private double? panOriginX;
    private double panOriginStart;
    private double? markStart;
    private double? markEnd;
    private int markChannel;
    private string? markText;
    private long breathedAt;

    private bool NoWaves => recording is null || !Waves.Any();

    private bool ShowPaper => !loading && Shown.Any();

    private bool AllShown => Waves.Any() && hiddenChannels.Count == 0;

    private bool notchSkipped =>
        notch && Waves.Any(signal => signal.SampleRateHz is double rate && 50 >= rate * 0.45);

    private IEnumerable<EdfSignal> Waves =>
        recording?.Signals.Where(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0) ?? [];

    private IEnumerable<EdfSignal> Shown => Waves.Where(signal => !hiddenChannels.Contains(signal.Index));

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
            var total = Waves.Count();
            var visible = Shown.Count();
            var countText = visible == total ? $"{total} кан." : $"{visible} из {total} кан.";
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
            var notchText = notch ? "50 Гц" : "выкл";
            return $"{fileName} · {WindowLabel} · {uvPerMm.ToString("0.##", russian)} мкВ/мм · {mmPerSec.ToString("0.##", russian)} мм/с · ФВЧ {high} · ФНЧ {low} · режектор {notchText}";
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            module = await Js.InvokeAsync<IJSObjectReference>("import", "./js/trace.js");
            resizeRef = DotNetObjectReference.Create(this);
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

    private void OpenExample()
    {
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

    private async Task OnNotch(ChangeEventArgs args)
    {
        notch = args.Value switch
        {
            bool value => value,
            string text => bool.TryParse(text, out var parsed) && parsed,
            _ => false,
        };
        await DrawCore();
    }

    private async Task Slide(ChangeEventArgs args)
    {
        if (!double.TryParse(args.Value?.ToString(), NumberStyles.Float, invariant, out var value))
            return;
        viewStart = Clamp(value);
        await DrawCore();
    }

    private async Task ToggleRuler()
    {
        rulerOn = !rulerOn;
        if (rulerOn)
            return;
        ClearMark();
        await DrawCore();
    }

    private void OpenReport() => reportOpen = true;

    private void CloseReport() => reportOpen = false;

    private async Task Print()
    {
        if (module is null)
            return;
        await module.InvokeVoidAsync("printPage");
    }

    private async Task PointerDown(PointerEventArgs args)
    {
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

        var signal = waves[markChannel];
        var rate = signal.SampleRateHz!.Value;
        var filter = new DisplayFilter(highPass, lowPass, notch);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var readStart = Math.Max(0, start - pad);
        var readEnd = Math.Min(recording.RecordedSpanSeconds, end + pad);
        double? peak = null;
        await SetBusy(true);
        try
        {
            if (readEnd - readStart >= 1e-6)
            {
                var window = recording.ReadPhysical(signal.Index, readStart, readEnd - readStart);
                if (filter.HighPassHz is not null || filter.LowPassHz is not null || filter.Notch50Hz)
                    DisplayFilterEngine.Apply(window.Samples, rate, filter);
                var from = (int)Math.Round((start - readStart) * rate, MidpointRounding.AwayFromZero);
                var count = (int)Math.Round((end - start) * rate, MidpointRounding.AwayFromZero);
                from = Math.Clamp(from, 0, window.Samples.Length);
                count = Math.Clamp(count, 0, window.Samples.Length - from);
                peak = WaveMeasure.PeakToPeak(window.Samples.AsSpan(from, count));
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

    private async Task DrawCore()
    {
        if (drawing)
        {
            drawAgain = true;
            return;
        }

        drawing = true;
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

        var filter = new DisplayFilter(highPass, lowPass, notch);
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
                var channel = RasterChannel(waves[i], filter, pad, start, visible);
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

    private ChannelPayload RasterChannel(EdfSignal signal, DisplayFilter filter, double pad, double start, double visible)
    {
        var rate = signal.SampleRateHz!.Value;
        var readStart = Math.Max(0, start - pad);
        var readEnd = Math.Min(recording!.RecordedSpanSeconds, start + visible + pad);
        if (readEnd - readStart < 1e-6)
            return Blank(paperWidth);

        var window = recording.ReadPhysical(signal.Index, readStart, readEnd - readStart);
        if (filter.HighPassHz is not null || filter.LowPassHz is not null || filter.Notch50Hz)
            DisplayFilterEngine.Apply(window.Samples, rate, filter);

        var from = (int)Math.Round((start - readStart) * rate, MidpointRounding.AwayFromZero);
        var count = (int)Math.Round(visible * rate, MidpointRounding.AwayFromZero);
        from = Math.Clamp(from, 0, window.Samples.Length);
        count = Math.Clamp(count, 0, window.Samples.Length - from);
        var expected = Math.Max(count, (int)Math.Round(visible * rate, MidpointRounding.AwayFromZero));
        var slice = new double[expected];
        Array.Fill(slice, double.NaN);
        if (count > 0)
            Array.Copy(window.Samples, from, slice, 0, Math.Min(count, expected));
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
        reportOpen = false;
        reportDraft = new ReportDraft();
        hiddenChannels.Clear();
        ClearMark();
    }

    private void ClearMark()
    {
        markStart = null;
        markEnd = null;
        markText = null;
        markChannel = 0;
        rulerDrag = false;
    }

    private bool IsShown(EdfSignal signal) => !hiddenChannels.Contains(signal.Index);

    private async Task ToggleChannel(EdfSignal signal, ChangeEventArgs args)
    {
        if (args.Value is true)
            hiddenChannels.Remove(signal.Index);
        else
            hiddenChannels.Add(signal.Index);
        await VisibilityChanged();
    }

    private async Task ToggleAllChannels(ChangeEventArgs args)
    {
        hiddenChannels.Clear();
        if (args.Value is not true)
        {
            foreach (var signal in Waves)
                hiddenChannels.Add(signal.Index);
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
        recording?.Dispose();
        held?.Dispose();
        resizeRef?.Dispose();
        if (module is not null)
            await module.DisposeAsync();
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
}
