using System.Reflection;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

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

    public static byte[] Create(ReportDraft draft, string examLine, IReadOnlyList<ProtocolProbe>? probes = null)
    {
        UseFace();
        using var document = new PdfDocument();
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

        sheet.Line(section, draft.Catalog.Title, 20, XBrushes.Black);
        foreach (var group in draft.Catalog.Groups)
        {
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

        return sheet.Finish();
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
        sheet.Paragraph(label, name, 14, new XSolidBrush(XColor.FromArgb(0x66, 0x70, 0x85)));
        sheet.Answer(body, value, tone, 16);
    }

    private static string Show(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();

    private static XFont Face(double size) => new("PT Sans", size, XFontStyleEx.Regular);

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
            new("PTSans");

        public byte[]? GetFont(string faceName)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Scanlink.Web.Fonts.PTSans-Regular.ttf")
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

        public void Answer(XFont font, string text, string tone, double step)
        {
            var color = tone switch
            {
                "ok" => XColor.FromArgb(0x1f, 0x8a, 0x4c),
                "warn" => XColor.FromArgb(0xd9, 0x92, 0x0b),
                "bad" => XColor.FromArgb(0xc2, 0x41, 0x41),
                _ => XColor.FromArgb(0x98, 0xa2, 0xb3),
            };
            var first = true;
            foreach (var line in Wrap(text, font, Right - Left - 14))
            {
                Need(step);
                if (first)
                {
                    graphics.DrawEllipse(new XSolidBrush(color), Left, y - 8, 7, 7);
                    first = false;
                }

                graphics.DrawString(line, font, XBrushes.Black, Left + 14, y);
                y += step;
            }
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

        private void Need(double height)
        {
            if (y + height <= Bottom)
                return;
            graphics.Dispose();
            graphics = Open();
        }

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
