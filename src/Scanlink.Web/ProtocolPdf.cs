using System.Reflection;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Scanlink.Signal;

namespace Scanlink.Web;

public readonly record struct ProtocolProbe(string Name, double StartSeconds, double Seconds);

public static class ProtocolPdf
{
    public const string ProbeLead = "Запись проходила по протоколу, включающему следующие физиологические состояния и провокационные пробы:";

    private const double Left = 48;
    private const double Right = 547;
    private const double Top = 48;
    private const double Bottom = 794;

    public static string Interval(ProtocolProbe probe) =>
        $"{Clock(probe.StartSeconds)}–{Clock(probe.StartSeconds + probe.Seconds)}";

    public static byte[] Create(
        ReportDraft draft,
        string examLine,
        IReadOnlyList<ProtocolProbe>? probes = null,
        IReadOnlyList<ProbeRhythm>? rhythm = null,
        IReadOnlyList<byte[]>? sheets = null)
    {
        UseFace();
        using var document = new PdfDocument();
        var imports = new List<PdfDocument>();
        document.Info.Title = "Протокол ЭЭГ-обследования";
        var sheet = new Sheet(document);
        var title = Face(16);
        var section = Face(13);
        var body = Face(11);
        var label = Face(10);

        sheet.Line(title, "Протокол ЭЭГ-обследования", 22, XBrushes.Black);
        sheet.Paragraph(body, examLine, 16, new XSolidBrush(XColor.FromArgb(0x3d, 0x4a, 0x5c)));
        sheet.Gap(8);

        if (draft.IncludePatient)
        {
            sheet.Line(section, "Данные пациента", 20, XBrushes.Black);
            Fact(sheet, label, body, "ФИО", Show(draft.PatientName));
            Fact(sheet, label, body, "Пол", Show(draft.Sex));
            Fact(sheet, label, body, "Возраст", PatientPassport.Phrase(draft.Age, draft.AgeMonths));
            Fact(sheet, label, body, "Диагноз", Show(draft.Diagnosis));
            sheet.Gap(6);
        }

        WriteProbes(sheet, section, body, probes);
        WriteRhythm(sheet, section, rhythm);

        sheet.Keep(64);
        sheet.Line(section, draft.Catalog.Title, 20, XBrushes.Black);
        foreach (var group in draft.Catalog.Groups)
        {
            sheet.Keep(36);
            sheet.Line(label, group.Title, 16, new XSolidBrush(XColor.FromArgb(0x3d, 0x4a, 0x5c)));
            foreach (var field in group.Fields)
            {
                var answer = draft.Answer(field.Key);
                Pair(sheet, label, body, field.Title, string.IsNullOrWhiteSpace(answer) ? "—" : answer.Trim(), draft.Catalog.ToneOf(field.Key, answer));
            }

            sheet.Gap(4);
        }

        if (draft.IncludePatient)
        {
            sheet.Gap(6);
            sheet.Line(section, "Заключение", 20, XBrushes.Black);
            sheet.Paragraph(body, Show(draft.Conclusion), 16, XBrushes.Black);
        }

        if (draft.IncludeDoctor)
        {
            sheet.Gap(6);
            sheet.Line(section, "Врач", 20, XBrushes.Black);
            sheet.Paragraph(body, Show(draft.DoctorName), 16, XBrushes.Black);
        }

        try
        {
            if (sheets is not null)
            {
                foreach (var file in sheets)
                {
                    var imported = PdfReader.Open(new MemoryStream(file), PdfDocumentOpenMode.Import);
                    imports.Add(imported);
                    for (var i = 0; i < imported.PageCount; i++)
                        document.AddPage(imported.Pages[i]);
                }
            }

            return sheet.Finish();
        }
        finally
        {
            foreach (var imported in imports)
                imported.Dispose();
        }
    }

    private static void WriteProbes(Sheet sheet, XFont section, XFont body, IReadOnlyList<ProtocolProbe>? probes)
    {
        if (probes is null || probes.Count == 0)
            return;

        sheet.Line(section, "Пробы", 20, XBrushes.Black);
        sheet.Paragraph(body, ProbeLead, 16, XBrushes.Black);
        foreach (var probe in probes)
        {
            var name = string.IsNullOrWhiteSpace(probe.Name) ? "—" : probe.Name.Trim();
            sheet.Paragraph(body, "– " + name + "   " + Interval(probe), 16, XBrushes.Black);
        }

        sheet.Gap(6);
    }

    private static void WriteRhythm(Sheet sheet, XFont section, IReadOnlyList<ProbeRhythm>? rhythm)
    {
        if (rhythm is null || rhythm.Count == 0)
            return;

        var cell = Face(7);
        var head = Face(7.5);
        var regions = new[] { RhythmRegion.Anterior, RhythmRegion.Central, RhythmRegion.Posterior };
        var greek = new[] { "δ", "θ", "α", "β" };

        var amplitude = new List<PdfCell[]>();
        foreach (var row in rhythm)
        {
            var cells = new List<PdfCell> { new(row.Name, Left: true) };
            foreach (var region in regions)
            {
                foreach (var value in row.Amplitude(region))
                    cells.Add(new(RhythmTables.Microvolts(value)));
            }

            amplitude.Add(cells.ToArray());
        }

        sheet.Grid(
            section,
            RhythmTables.AmplitudeTitle,
            head,
            cell,
            Columns(13, 0.22),
            [
                [
                    new("Проба", Rows: 2, Left: true),
                    new("Передние", 4),
                    new("Центральные", 4),
                    new("Задние", 4),
                ],
                greek.Concat(greek).Concat(greek).Select(letter => new PdfCell(letter)).ToArray(),
            ],
            amplitude);
        sheet.Gap(8);

        sheet.Grid(
            section,
            RhythmTables.AsymmetryTitle,
            head,
            cell,
            Columns(5, 0.28),
            [[
                new("Проба", Left: true),
                new("Дельта"),
                new("Тета"),
                new("Альфа"),
                new("Бета"),
            ]],
            rhythm.Select(row => new PdfCell[]
            {
                new(row.Name, Left: true),
                new(row.Asymmetry[0] ?? ""),
                new(row.Asymmetry[1] ?? ""),
                new(row.Asymmetry[2] ?? ""),
                new(row.Asymmetry[3] ?? ""),
            }).ToArray());
        sheet.Gap(8);

        SideTable(sheet, section, head, cell, rhythm, RhythmTables.SlowTitle, slow: true);
        sheet.Gap(8);
        SideTable(sheet, section, head, cell, rhythm, RhythmTables.AlphaTitle, slow: false);
        sheet.Gap(6);
    }

    private static void SideTable(Sheet sheet, XFont section, XFont head, XFont cell, IReadOnlyList<ProbeRhythm> rhythm, string title, bool slow)
    {
        var regions = new[] { RhythmRegion.Anterior, RhythmRegion.Central, RhythmRegion.Posterior };
        var body = new List<PdfCell[]>();
        foreach (var row in rhythm)
        {
            var cells = new List<PdfCell> { new(row.Name, Left: true) };
            foreach (var region in regions)
            {
                var pair = slow ? row.Slow(region) : row.Alpha(region);
                cells.Add(new(pair[0] ?? ""));
                cells.Add(new(pair[1] ?? ""));
            }

            body.Add(cells.ToArray());
        }

        sheet.Grid(
            section,
            title,
            head,
            cell,
            Columns(7, 0.24),
            [
                [
                    new("Проба", Rows: 2, Left: true),
                    new("Передние", 2),
                    new("Центральные", 2),
                    new("Задние", 2),
                ],
                [new("S"), new("D"), new("S"), new("D"), new("S"), new("D")],
            ],
            body);
    }

    private static double[] Columns(int count, double probeShare)
    {
        var total = Right - Left;
        var probe = Math.Round(total * probeShare, 2);
        var rest = (total - probe) / (count - 1);
        var widths = new double[count];
        widths[0] = probe;
        var used = probe;
        for (var i = 1; i < count - 1; i++)
        {
            widths[i] = rest;
            used += rest;
        }

        widths[^1] = total - used;
        return widths;
    }

    private static string Clock(double seconds)
    {
        var whole = Math.Max(0, (int)Math.Round(seconds));
        return $"{whole / 3600:00}:{whole / 60 % 60:00}:{whole % 60:00}";
    }

    private static void Fact(Sheet sheet, XFont label, XFont body, string name, string value)
    {
        var gray = new XSolidBrush(XColor.FromArgb(0x66, 0x70, 0x85));
        sheet.Paragraph(label, name, 14, gray);
        sheet.Paragraph(body, value, 16, XBrushes.Black);
    }

    private static void Pair(Sheet sheet, XFont label, XFont body, string name, string value, string tone)
    {
        var color = tone switch
        {
            "ok" => XColor.FromArgb(0x1f, 0x8a, 0x4c),
            "warn" => XColor.FromArgb(0xd9, 0x92, 0x0b),
            "bad" => XColor.FromArgb(0xc2, 0x41, 0x41),
            _ => XColor.FromArgb(0x98, 0xa2, 0xb3),
        };
        sheet.SplitRow(label, body, name, value, color);
    }

    private readonly record struct PdfCell(string Text, int Span = 1, int Rows = 1, bool Left = false);

    private static string Show(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();

    private static XFont Face(double size) => new("PT Sans", size, XFontStyleEx.Regular);

    // В PT Sans нет δ θ α β, поэтому эти четыре буквы берутся из Noto Sans.
    private static XFont BandFace(double size) => new("Noto Sans", size, XFontStyleEx.Regular);

    private static bool IsBandLetter(string text) => text is "δ" or "θ" or "α" or "β";

    public static void UseFace() => EnsureFont();

    private static void EnsureFont()
    {
        if (GlobalFontSettings.FontResolver is FaceResolver)
            return;
        GlobalFontSettings.FontResolver = new FaceResolver();
    }

    private sealed class FaceResolver : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
            new(familyName == "Noto Sans" ? "NotoSansGreek" : "PTSans");

        public byte[]? GetFont(string faceName)
        {
            var resource = faceName == "NotoSansGreek"
                ? "Scanlink.Web.Fonts.NotoSans-Greek.ttf"
                : "Scanlink.Web.Fonts.PTSans-Regular.ttf";
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException("Шрифт протокола не найден.");
            var font = new byte[stream.Length];
            stream.ReadExactly(font);
            return font;
        }
    }

    private sealed class Sheet
    {
        private readonly PdfDocument document;
        private XGraphics graphics;
        private double y = Top;

        public Sheet(PdfDocument document)
        {
            this.document = document;
            graphics = Open();
        }

        public void Gap(double height) => y += height;

        public void Keep(double height)
        {
            if (y <= Top || y + height <= Bottom)
                return;
            graphics.Dispose();
            graphics = Open();
        }

        public void Line(XFont font, string text, double step, XBrush brush)
        {
            foreach (var line in Wrap(text, font, Right - Left))
            {
                Need(step);
                graphics.DrawString(line, font, brush, Left, y);
                y += step;
            }
        }

        public void Paragraph(XFont font, string text, double step, XBrush brush) =>
            Line(font, text, step, brush);

        public void SplitRow(XFont leftFont, XFont rightFont, string name, string value, XColor dot)
        {
            var gap = 16.0;
            var total = Right - Left;
            var leftWidth = total / 2.2;
            var rightWidth = total - leftWidth - gap;
            var leftLines = Wrap(name, leftFont, leftWidth);
            var rightLines = Wrap(value, rightFont, Math.Max(8, rightWidth - 14));
            var leftStep = 14.0;
            var rightStep = 16.0;
            var height = Math.Max(leftLines.Count * leftStep, Math.Max(1, rightLines.Count) * rightStep);
            if (y > Top && y + height > Bottom)
            {
                graphics.Dispose();
                graphics = Open();
            }

            var gray = new XSolidBrush(XColor.FromArgb(0x66, 0x70, 0x85));
            var rightX = Left + leftWidth + gap;
            var leftState = graphics.Save();
            graphics.IntersectClip(new XRect(Left, y - 12, leftWidth, height + 14));
            for (var i = 0; i < leftLines.Count; i++)
                graphics.DrawString(leftLines[i], leftFont, gray, Left, y + i * leftStep);
            graphics.Restore(leftState);

            var rightState = graphics.Save();
            graphics.IntersectClip(new XRect(rightX, y - 12, rightWidth, height + 14));
            graphics.DrawEllipse(new XSolidBrush(dot), rightX, y - 8, 7, 7);
            for (var i = 0; i < rightLines.Count; i++)
                graphics.DrawString(rightLines[i], rightFont, XBrushes.Black, rightX + 14, y + i * rightStep);
            graphics.Restore(rightState);

            y += height + 2;
        }

        public void Grid(XFont section, string title, XFont headerFont, XFont bodyFont, double[] widths, PdfCell[][] header, IReadOnlyList<PdfCell[]> rows)
        {
            var titleLines = Wrap(title, section, Right - Left);
            var titleHeight = titleLines.Count * 18;
            var headerHeight = header.Length * HeaderRow;
            var sample = rows.Count == 0 ? HeaderRow : RowHeight(rows[0], bodyFont, widths);
            if (y > Top && y + titleHeight + headerHeight + sample > Bottom)
            {
                graphics.Dispose();
                graphics = Open();
            }

            foreach (var line in titleLines)
            {
                graphics.DrawString(line, section, XBrushes.Black, Left, y);
                y += 18;
            }

            DrawHeader(header, headerFont, widths);
            foreach (var row in rows)
            {
                var height = RowHeight(row, bodyFont, widths);
                if (y + height > Bottom)
                {
                    graphics.Dispose();
                    graphics = Open();
                    DrawHeader(header, headerFont, widths);
                }

                Paint(row, bodyFont, height, header: false, new int[widths.Length], widths);
            }

            y += 12;
        }

        public byte[] Finish()
        {
            graphics.Dispose();
            using var output = new MemoryStream();
            document.Save(output);
            return output.ToArray();
        }

        private XGraphics Open()
        {
            var page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            y = Top;
            return XGraphics.FromPdfPage(page);
        }

        private const double HeaderRow = 14;

        private void Need(double height)
        {
            if (y + height <= Bottom)
                return;
            graphics.Dispose();
            graphics = Open();
        }

        private void DrawHeader(PdfCell[][] header, XFont font, double[] widths)
        {
            var pending = new int[widths.Length];
            foreach (var row in header)
                Paint(row, font, HeaderRow, header: true, pending, widths);
        }

        private double RowHeight(PdfCell[] cells, XFont font, double[] widths)
        {
            var lines = 1;
            var column = 0;
            foreach (var cell in cells)
            {
                var span = Math.Max(1, cell.Span);
                var width = 0.0;
                for (var i = 0; i < span && column + i < widths.Length; i++)
                    width += widths[column + i];
                lines = Math.Max(lines, Wrap(cell.Text, font, Math.Max(4, width - 6)).Count);
                column += span;
            }

            return lines * LineHeight(font) + 4;
        }

        private void Paint(PdfCell[] cells, XFont font, double rowHeight, bool header, int[] pending, double[] widths)
        {
            var x = Left;
            var column = 0;
            var index = 0;
            while (column < widths.Length)
            {
                if (pending[column] > 0)
                {
                    x += widths[column];
                    pending[column]--;
                    column++;
                    continue;
                }

                var cell = index < cells.Length ? cells[index++] : new PdfCell("");
                var span = Math.Max(1, cell.Span);
                if (column + span > widths.Length)
                    span = widths.Length - column;
                var width = 0.0;
                for (var i = 0; i < span; i++)
                    width += widths[column + i];
                var rows = Math.Max(1, cell.Rows);
                DrawCell(x, y, width, rowHeight * rows, cell.Text, font, header, cell.Left);
                for (var i = 0; i < span; i++)
                    pending[column + i] = rows - 1;
                x += width;
                column += span;
            }

            y += rowHeight;
        }

        private void DrawCell(double x, double top, double width, double height, string text, XFont font, bool header, bool left)
        {
            var rect = new XRect(x, top, width, height);
            if (header)
                graphics.DrawRectangle(new XSolidBrush(XColor.FromArgb(0xf7, 0xf4, 0xea)), rect);
            graphics.DrawRectangle(new XPen(XColor.FromArgb(0xc8, 0xc2, 0xb4), 0.5), rect);
            if (string.IsNullOrEmpty(text))
                return;

            var pad = 3.0;
            var drawFont = IsBandLetter(text) ? BandFace(font.Size) : font;
            var lines = Wrap(text, drawFont, Math.Max(4, width - pad * 2));
            var step = LineHeight(drawFont);
            var block = lines.Count * step;
            var baseline = top + Math.Max(pad, (height - block) / 2) + drawFont.Size * 0.78;
            var state = graphics.Save();
            graphics.IntersectClip(new XRect(x + 0.8, top + 0.8, Math.Max(1, width - 1.6), Math.Max(1, height - 1.6)));
            foreach (var line in lines)
            {
                var measured = graphics.MeasureString(line, drawFont).Width;
                var textX = left ? x + pad : x + Math.Max(pad, (width - measured) / 2);
                graphics.DrawString(line, drawFont, XBrushes.Black, textX, baseline);
                baseline += step;
            }

            graphics.Restore(state);
        }

        private static double LineHeight(XFont font) => Math.Max(font.Size + 1.5, 9);

        private List<string> Wrap(string text, XFont font, double width)
        {
            var lines = new List<string>();
            foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = "";
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var trial = line.Length == 0 ? word : line + " " + word;
                    if (graphics.MeasureString(trial, font).Width <= width)
                    {
                        line = trial;
                        continue;
                    }

                    if (line.Length > 0)
                        lines.Add(line);
                    line = word;
                }

                lines.Add(line.Length == 0 ? "" : line);
            }

            return lines.Count == 0 ? [""] : lines;
        }
    }
}
