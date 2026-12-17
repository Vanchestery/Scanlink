using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Scanlink.Web;

public sealed class TraceStrip
{
    public string Label { get; init; } = "";

    public double SampleRateHz { get; init; }

    public double[] Samples { get; init; } = [];

    /// <summary>Своя шкала поликанала. Пусто — общая шкала листа.</summary>
    public double? UnitsPerMm { get; init; }

    public bool Clip { get; init; }
}

public sealed class TraceNote
{
    public double Start { get; init; }

    public double End { get; init; }

    public int Channel { get; init; } = -1;

    public string Name { get; init; } = "";

    public bool Circle { get; init; }

    public double Amplitude { get; init; }

    public double Top { get; init; }

    public double Bottom { get; init; }
}

public static class TracePdf
{
    public const int MaxPages = 200;

    private const double PtPerMm = 72d / 25.4d;
    private const double Edge = 12;
    private const double CaliperColumn = 16;
    private const double Footer = 46;
    private const double AxisDrop = 14;
    private const double ProbeMark = 16;
    private const double HeaderInset = 10 * PtPerMm;

    private static readonly string[] ProbeColors = ["#1d6b52", "#1d4e89", "#9a3412", "#6b3fa0", "#0f766e", "#a16207", "#9f1239", "#3f6212"];

    public static double PageSeconds(bool landscape, double mmPerSec)
    {
        var width = ContentWidth(landscape) / PtPerMm;
        return Math.Max(0.5, width / Math.Max(1, mmPerSec));
    }

    public static double FitMmPerSec(bool landscape, double seconds, double screenMmPerSec)
    {
        var natural = PageSeconds(landscape, Math.Max(1, screenMmPerSec));
        if (seconds <= natural)
            return screenMmPerSec;
        return screenMmPerSec * natural / seconds * 0.995;
    }

    public static byte[] Create(
        bool landscape,
        string patient,
        string examLine,
        double startSeconds,
        double mmPerSec,
        double uvPerMm,
        double caliperUv,
        IReadOnlyList<TraceStrip> strips,
        IReadOnlyList<ProtocolProbe> probes,
        IReadOnlyList<TraceNote> notes)
    {
        ProtocolPdf.UseFace();
        var duration = strips.Count == 0 ? 0 : strips.Max(strip => strip.SampleRateHz > 0 ? strip.Samples.Length / strip.SampleRateHz : 0);
        var pageSeconds = PageSeconds(landscape, mmPerSec);
        var pages = Math.Max(1, (int)Math.Ceiling(duration / pageSeconds));
        if (pages > MaxPages)
            throw new InvalidOperationException("Слишком много листов.");

        using var document = new PdfDocument();
        document.Info.Title = "Лента ЭЭГ";
        var trace = new XPen(XColor.FromArgb(0x1e, 0x3a, 0x8a), 0.6);
        var poly = new XPen(XColor.FromArgb(0xc6, 0x28, 0x28), 0.6);
        var scale = new XPen(XColors.Black, 0.9);
        var hair = new XPen(XColor.FromArgb(0xe7, 0xdc, 0xc0), 0.4);
        var framePen = new XPen(XColors.Black, 1);
        var noteFill = new XSolidBrush(XColor.FromArgb(90, 0xf4, 0xc4, 0xa0));
        var lead = new XSolidBrush(XColor.FromArgb(0xff, 0x10, 0x10));
        var title = new XFont("PT Sans", 13, XFontStyleEx.Regular);
        var body = new XFont("PT Sans", 9, XFontStyleEx.Regular);
        var label = new XFont("PT Sans", 8, XFontStyleEx.Regular);
        var ptPerUv = PtPerMm / Math.Max(0.1, uvPerMm);

        for (var pageIndex = 0; pageIndex < pages; pageIndex++)
        {
            var pageWidth = landscape ? 841.89 : 595.28;
            var pageHeight = landscape ? 595.28 : 841.89;
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(pageWidth);
            page.Height = XUnit.FromPoint(pageHeight);
            using var graphics = XGraphics.FromPdfPage(page);
            var pageStart = startSeconds + pageIndex * pageSeconds;
            var cursor = 16d;
            const string sheetTitle = "Лента ЭЭГ";
            var titleWidth = graphics.MeasureString(sheetTitle, title).Width;
            graphics.DrawString(sheetTitle, title, XBrushes.Black, pageWidth - Edge - titleWidth, cursor);
            cursor += 14;
            if (!string.IsNullOrWhiteSpace(patient))
            {
                graphics.DrawString(patient.Trim(), body, XBrushes.Black, HeaderInset, cursor);
                cursor += 12;
            }

            graphics.DrawString(examLine, body, new XSolidBrush(XColor.FromArgb(0x3d, 0x4a, 0x5c)), HeaderInset, cursor);
            var top = cursor + 8;
            var bottom = pageHeight - Footer;
            var left = Edge;
            var width = ContentWidth(landscape);
            var count = Math.Max(1, strips.Count);
            var pitch = (bottom - top) / count;
            var state = graphics.Save();
            graphics.IntersectClip(new XRect(left, top, width, bottom - top));

            for (var i = 0; i < strips.Count; i++)
            {
                var baseline = top + i * pitch + pitch / 2;
                graphics.DrawLine(hair, left, baseline, left + width, baseline);
                var units = strips[i].UnitsPerMm ?? uvPerMm;
                var scalePerUnit = PtPerMm / Math.Max(0.1, units);
                if (strips[i].Clip)
                {
                    var row = graphics.Save();
                    graphics.IntersectClip(new XRect(left, baseline - pitch / 2, width, pitch));
                    DrawStrip(graphics, poly, strips[i], startSeconds, pageStart, pageSeconds, left, width, baseline, scalePerUnit);
                    graphics.Restore(row);
                }
                else
                {
                    DrawStrip(graphics, trace, strips[i], startSeconds, pageStart, pageSeconds, left, width, baseline, ptPerUv);
                }
            }

            DrawProbes(graphics, probes, pageStart, pageSeconds, left, width, top, bottom - top);
            DrawNotes(graphics, notes, pageStart, pageSeconds, left, width, top, bottom - top, framePen, noteFill, label);
            graphics.Restore(state);

            for (var i = 0; i < strips.Count; i++)
            {
                var baseline = top + i * pitch + pitch / 2;
                DrawLeadName(graphics, label, lead, strips[i].Label, left + 2, baseline + 3);
                if (strips[i].Clip)
                    continue;
                var bar = caliperUv * ptPerUv;
                var x = left + width + 6;
                graphics.DrawLine(scale, x, baseline, x, baseline - bar);
                graphics.DrawLine(scale, x - 3, baseline, x + 3, baseline);
                graphics.DrawLine(scale, x - 3, baseline - bar, x + 3, baseline - bar);
            }

            var lastEeg = -1;
            for (var i = 0; i < strips.Count; i++)
            {
                if (!strips[i].Clip)
                    lastEeg = i;
            }

            if (lastEeg >= 0)
            {
                var last = top + lastEeg * pitch + pitch / 2;
                graphics.DrawString($"{caliperUv:0} мкВ", label, XBrushes.Black, left + width - 34, last + 11);
            }

            var second = Math.Min(width * 0.18, mmPerSec * PtPerMm);
            DrawTimeScale(graphics, scale, label, pageStart, pageSeconds, left, width, bottom, second);
            DrawProbeScale(graphics, label, probes, pageStart, pageSeconds, left, width, bottom);
        }

        using var output = new MemoryStream();
        document.Save(output);
        return output.ToArray();
    }

    private static double ContentWidth(bool landscape) =>
        (landscape ? 841.89 : 595.28) - Edge - Edge - CaliperColumn;

    private static void DrawLeadName(XGraphics graphics, XFont font, XBrush ink, string text, double x, double y)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        graphics.DrawString(text, font, XBrushes.White, x - 0.6, y);
        graphics.DrawString(text, font, XBrushes.White, x + 0.6, y);
        graphics.DrawString(text, font, XBrushes.White, x, y - 0.6);
        graphics.DrawString(text, font, XBrushes.White, x, y + 0.6);
        graphics.DrawString(text, font, ink, x, y);
    }

    private static void DrawStrip(XGraphics graphics, XPen pen, TraceStrip strip, double origin, double pageStart, double pageSeconds, double left, double width, double baseline, double ptPerUv)
    {
        if (strip.SampleRateHz <= 0 || strip.Samples.Length < 2)
            return;

        var from = Math.Max(0, (int)Math.Floor((pageStart - origin) * strip.SampleRateHz));
        var to = Math.Min(strip.Samples.Length - 1, (int)Math.Ceiling((pageStart + pageSeconds - origin) * strip.SampleRateHz));
        if (to - from < 1)
            return;

        var step = Math.Max(1, (to - from) / (int)Math.Max(40, width * 2));
        var batch = new List<XPoint>(800);
        for (var i = from; i <= to; i += step)
        {
            var value = strip.Samples[i];
            if (double.IsNaN(value))
            {
                Flush(graphics, pen, batch);
                continue;
            }

            var time = origin + i / strip.SampleRateHz;
            batch.Add(new XPoint(left + (time - pageStart) / pageSeconds * width, baseline - value * ptPerUv));
            if (batch.Count == 800)
                Flush(graphics, pen, batch);
        }

        Flush(graphics, pen, batch);
    }

    private static void Flush(XGraphics graphics, XPen pen, List<XPoint> batch)
    {
        if (batch.Count >= 2)
            graphics.DrawLines(pen, batch.ToArray());
        batch.Clear();
    }

    private static void DrawProbes(XGraphics graphics, IReadOnlyList<ProtocolProbe> probes, double pageStart, double pageSeconds, double left, double width, double top, double height)
    {
        for (var i = 0; i < probes.Count; i++)
        {
            var probe = probes[i];
            var pen = new XPen(XColor.FromArgb(255, Hex(ProbeColors[i % ProbeColors.Length])), 0.8);
            DrawInstant(graphics, pen, probe.StartSeconds, pageStart, pageSeconds, left, width, top, height);
            DrawInstant(graphics, pen, probe.StartSeconds + probe.Seconds, pageStart, pageSeconds, left, width, top, height);
        }
    }

    private static void DrawNotes(XGraphics graphics, IReadOnlyList<TraceNote> notes, double pageStart, double pageSeconds, double left, double width, double top, double height, XPen pen, XBrush fill, XFont font)
    {
        foreach (var note in notes)
        {
            var x0 = left + (note.Start - pageStart) / pageSeconds * width;
            var x1 = left + (note.End - pageStart) / pageSeconds * width;
            var bandLeft = Math.Min(x0, x1);
            var bandWidth = Math.Max(1.5, Math.Abs(x1 - x0));
            if (bandLeft > left + width || bandLeft + bandWidth < left)
                continue;

            var clipLeft = Math.Max(left, bandLeft);
            var clipRight = Math.Min(left + width, bandLeft + bandWidth);
            var band = Math.Max(1, clipRight - clipLeft);
            graphics.DrawRectangle(fill, clipLeft, top, band, height);
            var textY = top + 8;
            if (note.Bottom > note.Top)
            {
                var frameY = top + note.Top * height;
                var frameHeight = Math.Max(6, (note.Bottom - note.Top) * height);
                var radius = Math.Min(8, band / 2);
                radius = Math.Min(radius, frameHeight / 2);
                graphics.DrawRoundedRectangle(pen, new XRect(clipLeft, frameY, band, frameHeight), new XSize(radius, radius));
                textY = frameY + 6;
            }

            if (string.IsNullOrWhiteSpace(note.Name))
                continue;

            var state = graphics.Save();
            graphics.IntersectClip(new XRect(left, top, width, height));
            graphics.TranslateTransform(clipLeft + 10, textY);
            graphics.RotateTransform(90);
            graphics.DrawString(note.Name.Trim(), font, XBrushes.Black, 0, 0);
            graphics.Restore(state);
        }
    }

    private static void DrawInstant(XGraphics graphics, XPen pen, double time, double pageStart, double pageSeconds, double left, double width, double top, double height)
    {
        if (time < pageStart || time > pageStart + pageSeconds)
            return;
        var x = left + (time - pageStart) / pageSeconds * width;
        graphics.DrawLine(pen, x, top, x, top + height);
    }

    private static XColor Hex(string html)
    {
        var rgb = Convert.ToInt32(html.TrimStart('#'), 16);
        return XColor.FromArgb(0xff, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    }

    private static readonly double[] TimeSteps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600];

    private static void DrawTimeScale(XGraphics graphics, XPen pen, XFont font, double pageStart, double pageSeconds, double left, double width, double bottom, double second)
    {
        var ink = new XSolidBrush(XColor.FromArgb(0x3d, 0x4a, 0x5c));
        var axis = bottom + AxisDrop;
        graphics.DrawLine(pen, left, axis, left + width, axis);
        var barLeft = left + width - second;
        graphics.DrawLine(pen, barLeft, axis - 4, left + width, axis - 4);
        graphics.DrawString("1 с", font, XBrushes.Black, barLeft, axis - 6);
        var step = TimeStep(pageSeconds, width);
        var first = Math.Ceiling((pageStart - 1e-6) / step) * step;
        if (first < pageStart)
            first += step;
        for (var t = first; t <= pageStart + pageSeconds + 1e-4; t += step)
        {
            var x = left + (t - pageStart) / pageSeconds * width;
            if (x < left - 0.4 || x > left + width + 0.4)
                continue;
            graphics.DrawLine(pen, x, axis - 4, x, axis);
            var text = Clock(t);
            var size = graphics.MeasureString(text, font);
            var textX = x - size.Width / 2;
            if (textX < left - 1 || textX + size.Width > barLeft - 4)
                continue;
            graphics.DrawString(text, font, ink, textX, axis - 6);
        }
    }

    private static void DrawProbeScale(XGraphics graphics, XFont font, IReadOnlyList<ProtocolProbe> probes, double pageStart, double pageSeconds, double left, double width, double bottom)
    {
        if (probes.Count == 0 || pageSeconds <= 0)
            return;

        var axis = bottom + AxisDrop;
        var mark = axis + ProbeMark;
        var pageEnd = pageStart + pageSeconds;
        for (var i = 0; i < probes.Count; i++)
        {
            var probe = probes[i];
            var start = probe.StartSeconds;
            var end = start + probe.Seconds;
            if (end <= pageStart || start >= pageEnd)
                continue;

            var color = new XSolidBrush(Hex(ProbeColors[i % ProbeColors.Length]));
            var pen = new XPen(Hex(ProbeColors[i % ProbeColors.Length]), 1.2);
            var from = Math.Max(start, pageStart);
            var to = Math.Min(end, pageEnd);
            var x0 = left + (from - pageStart) / pageSeconds * width;
            var x1 = left + (to - pageStart) / pageSeconds * width;
            graphics.DrawLine(pen, x0, mark, Math.Max(x0 + 1.5, x1), mark);
            if (start >= pageStart && start <= pageEnd)
                graphics.DrawLine(pen, x0, axis, x0, mark);
            if (end >= pageStart && end <= pageEnd)
                graphics.DrawLine(pen, left + (end - pageStart) / pageSeconds * width, axis, left + (end - pageStart) / pageSeconds * width, mark);

            var name = probe.Name.Trim();
            if (name.Length == 0)
                continue;
            var size = graphics.MeasureString(name, font);
            var textX = x0 + 3;
            if (textX + size.Width > left + width - 2)
                textX = Math.Max(left, left + width - size.Width - 2);
            graphics.DrawString(name, font, color, textX, mark - 4);
        }
    }

    private static double TimeStep(double seconds, double width)
    {
        var needed = seconds / Math.Max(1, width / 42);
        foreach (var step in TimeSteps)
        {
            if (step >= needed - 0.01)
                return step;
        }

        return TimeSteps[^1];
    }

    private static string Clock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds));
        return whole >= 3600
            ? $"{whole / 3600}:{(whole / 60) % 60:00}:{whole % 60:00}"
            : $"{whole / 60}:{whole % 60:00}";
    }
}
