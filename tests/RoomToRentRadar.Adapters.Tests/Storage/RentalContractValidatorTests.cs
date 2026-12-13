using System.Globalization;
using System.Text;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using UglyToad.PdfPig;

namespace RoomToRentRadar.Adapters.Tests.Storage;

[TestFixture]
public sealed class RentalContractValidatorTests
{
    [TestCase("iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAFo9M/3AAAAHklEQVR4nGP4z8DwH4QZiGDQV2BUweBVMGrAiDAAALx+/hAJDdHGAAAAAElFTkSuQmCC", TestName = "Validate_Adam7Rgba16By16_AcceptsPng")]
    [TestCase("iVBORw0KGgoAAAANSUhEUgAAAAEAAAACCAYAAAHuhoaxAAAAEElEQVR4nGP4z8DwnwFEAAAT9gP9uKbxygAAAABJRU5ErkJggg==", TestName = "Validate_Adam7Rgba1By2_IgnoresEmptyPasses")]
    public void Validate_Adam7Png_AcceptsValidData(string base64)
    {
        var bytes = Convert.FromBase64String(base64);
        Assert.That(RentalContractValidator.Validate("image/png", bytes, CancellationToken.None), Is.EqualTo("image/png"));
    }

    [Test]
    public void Validate_PdfWithUnreadableSecondPage_ReturnsFieldError()
    {
        var bytes = CreatePdfWithSecondPageStream("/FlateDecode", "not zlib");
        using var document = PdfDocument.Open(bytes, new ParsingOptions { UseLenientParsing = false });
        Assert.That(document.NumberOfPages, Is.EqualTo(2));
        Assert.That(document.GetPage(1), Is.Not.Null);

        var exception = Assert.Throws<RentalConfirmationException>(() =>
            RentalContractValidator.Validate("application/pdf", bytes, CancellationToken.None));
        Assert.That(exception!.Code, Is.EqualTo("unreadable_file"));
        Assert.That(exception.Field, Is.EqualTo("contract"));
    }

    [Test]
    public void Validate_PdfWithValidFlateSecondPage_AcceptsDocument()
    {
        var bytes = CreatePdfWithSecondPageStream("[/ASCIIHexDecode /FlateDecode]", "789c2b5408040001e700e3>");
        Assert.That(RentalContractValidator.Validate("application/pdf", bytes, CancellationToken.None),
            Is.EqualTo("application/pdf"));
    }

    private static byte[] CreatePdfWithSecondPageStream(string filter, string streamData)
    {
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Resources << >> /Contents 5 0 R >>",
            FormattableString.Invariant($"<< /Length {streamData.Length} /Filter {filter} >>\nstream\n{streamData}\nendstream")
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var index = 0; index < objects.Length; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        var crossReferenceOffset = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        pdf.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{crossReferenceOffset}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }
}
