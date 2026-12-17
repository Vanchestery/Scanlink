using PdfSharp.Pdf.IO;
using Scanlink.Web;

namespace Scanlink.Host.Tests;

public class ProtocolPaperTests
{
    [Fact]
    public void A_protocol_pdf_carries_the_exam_and_a_probe_without_a_rhythm_table()
    {
        var draft = new ReportDraft
        {
            PatientName = "Лена",
            Sex = "Женский",
            Age = 34,
            Diagnosis = "наблюдение",
            Conclusion = "без особенностей",
            DoctorName = "Ян",
        };
        var probe = new ProtocolProbe("Фотостимуляция", 12, 30);

        var pdf = ProtocolPdf.Create(draft, "18.12.2026  ·  21 канал", [probe]);

        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf[..5]));
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        Assert.Equal("Протокол ЭЭГ-обследования", document.Info.Title);
        Assert.True(document.PageCount >= 1);
        Assert.Equal("00:00:12–00:00:42", ProtocolPdf.Interval(probe));
    }

    [Fact]
    public void A_tape_pdf_is_a_page_of_the_trace()
    {
        var pdf = TracePdf.Create(
            landscape: true,
            patient: "Лена",
            examLine: "18.12.2026",
            startSeconds: 0,
            mmPerSec: 30,
            uvPerMm: 7,
            caliperUv: 50,
            strips:
            [
                new TraceStrip
                {
                    Label = "Fp1",
                    SampleRateHz = 100,
                    Samples = new double[100],
                },
            ],
            probes: [],
            notes: []);

        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf[..5]));
        using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        Assert.Equal(1, document.PageCount);
    }
}
