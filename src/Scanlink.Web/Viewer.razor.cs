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
    private const double PitchPx = 42;
    private const double RulerPx = 22;
    private const long MaxBytes = 256L * 1024 * 1024;

    private static readonly double[] Sensitivities = [1, 2, 3, 5, 7, 10, 15, 20, 30, 50, 70, 100, 150, 200];
    private static readonly double[] Speeds = [5, 7.5, 15, 30, 60, 120];
    private static readonly double[] HighPassOptions = [0.16, 0.3, 0.5, 0.7, 1, 1.6, 2, 5, 10];
    private static readonly double[] LowPassOptions = [15, 30, 35, 40, 50, 70, 100];

    private readonly CultureInfo invariant = CultureInfo.InvariantCulture;

    [Inject]
    private IJSRuntime Js { get; set; } = default!;

    private IJSObjectReference? module;
    private DotNetObjectReference<Viewer>? resizeRef;
    private ElementReference paper;
    private ElementReference canvas;
    private string? watchedPaperId;
    private EdfRecording? recording;
    private MemoryStream? held;
    private string? fileName;
    private string? error;
    private bool loading;
    private bool redrawQueued;
    private bool drawing;
    private bool drawAgain;
    private int paperWidth = 800;
    private double viewStart;
    private double uvPerMm = 7;
    private double mmPerSec = 30;
    private double? highPass = 0.7;
    private double? lowPass = 35;
    private bool notch = true;
    private double? panOriginX;
    private double panOriginStart;

    private bool NoWaves => recording is null || !Waves.Any();

    private bool notchSkipped =>
        notch && Waves.Any(signal => signal.SampleRateHz is double rate && 50 >= rate * 0.45);

    private IEnumerable<EdfSignal> Waves =>
        recording?.Signals.Where(signal => !signal.IsAnnotation && signal.SampleRateHz is > 0) ?? [];

    private double VisibleSeconds =>
        paperWidth < 40 ? 10 : paperWidth / PixelsPerMillimetre / mmPerSec;

    private double MaxStart =>
        recording is null ? 0 : Math.Max(0, recording.RecordedSpanSeconds - VisibleSeconds);

    private string Summary
    {
        get
        {
            if (recording is null)
                return "файл никуда не уходит";
            var rate = Waves.Select(signal => signal.SampleRateHz).FirstOrDefault();
            var rateText = rate is null ? "" : $" · {rate:0} Гц";
            return $"{recording.Kind} · {FormatClock(recording.RecordedSpanSeconds)} · {Waves.Count()} кан.{rateText}";
        }
    }

    private string WindowLabel =>
        recording is null
            ? ""
            : $"{FormatClock(viewStart)} – {FormatClock(viewStart + VisibleSeconds)} / {FormatClock(recording.RecordedSpanSeconds)}";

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

        var width = await module.InvokeAsync<int>("width", paper);
        if (width < 40 || width == paperWidth)
            return;

        paperWidth = width;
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

    private async Task PointerDown(PointerEventArgs args)
    {
        if (recording is null || module is null)
            return;
        panOriginX = args.ClientX;
        panOriginStart = viewStart;
        await module.InvokeVoidAsync("capture", canvas, args.PointerId);
    }

    private async Task PointerMove(PointerEventArgs args)
    {
        if (panOriginX is null)
            return;
        var secondsPerPixel = 1 / (PixelsPerMillimetre * mmPerSec);
        viewStart = Clamp(panOriginStart - (args.ClientX - panOriginX.Value) * secondsPerPixel);
        await DrawCore();
    }

    private void PointerUp(PointerEventArgs _)
    {
        panOriginX = null;
    }

    private async Task MeasureAndDraw()
    {
        if (module is null || string.IsNullOrEmpty(paper.Id))
            return;
        var width = await module.InvokeAsync<int>("width", paper);
        var widthChanged = width >= 40 && width != paperWidth;
        if (width >= 40)
            paperWidth = width;
        viewStart = Clamp(viewStart);
        await DrawCore();
        if (widthChanged)
            StateHasChanged();
    }

    private async Task DrawCore()
    {
        if (drawing)
        {
            drawAgain = true;
            return;
        }

        drawing = true;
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
        }
    }

    private async Task DrawOnce()
    {
        if (module is null || recording is null || string.IsNullOrEmpty(canvas.Id) || paperWidth < 40)
            return;

        var filter = new DisplayFilter(highPass, lowPass, notch);
        var pad = DisplayFilterEngine.RecommendedPadSeconds(filter);
        var visible = VisibleSeconds;
        var start = Clamp(viewStart);
        var waves = Waves.ToArray();
        var channels = new ChannelPayload[waves.Length];
        for (var i = 0; i < waves.Length; i++)
        {
            var signal = waves[i];
            var rate = signal.SampleRateHz!.Value;
            var readStart = Math.Max(0, start - pad);
            var readEnd = Math.Min(recording.RecordedSpanSeconds, start + visible + pad);
            if (readEnd - readStart < 1e-6)
            {
                channels[i] = Blank(paperWidth);
                continue;
            }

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
            channels[i] = new ChannelPayload
            {
                Lower = Box(raster.Lower),
                Upper = Box(raster.Upper),
            };
        }

        await module.InvokeVoidAsync("draw", canvas, new DrawFrame
        {
            UvPerMm = uvPerMm,
            PxPerMm = PixelsPerMillimetre,
            PitchPx = PitchPx,
            RulerPx = RulerPx,
            StartSeconds = start,
            VisibleSeconds = visible,
            Channels = channels,
        });
    }

    private void Swap(EdfRecording opened, MemoryStream buffer, string name)
    {
        recording?.Dispose();
        held?.Dispose();
        recording = opened;
        held = buffer;
        fileName = name;
        viewStart = 0;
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
        public double RulerPx { get; set; }
        public double StartSeconds { get; set; }
        public double VisibleSeconds { get; set; }
        public ChannelPayload[] Channels { get; set; } = [];
    }

    private sealed class ChannelPayload
    {
        public double?[] Lower { get; set; } = [];
        public double?[] Upper { get; set; } = [];
    }
}
