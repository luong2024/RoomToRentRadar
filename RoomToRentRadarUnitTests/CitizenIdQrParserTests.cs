using RoomToRentRadar.Services.Profile;

namespace RoomToRentRadarUnitTests;

public class CitizenIdQrParserTests
{
    [Test]
    public void TryParse_ValidCitizenId_ReturnsAllFields()
    {
        var valid = CitizenIdQrParser.TryParse("001234567890||Nguyễn Văn An|02012000|Nam|Hà Nội|03012021", out var data);
        Assert.Multiple(() =>
        {
            Assert.That(valid, Is.True);
            Assert.That(data!.Number, Is.EqualTo("001234567890"));
            Assert.That(data.Name, Is.EqualTo("Nguyễn Văn An"));
            Assert.That(data.DateOfBirth, Is.EqualTo(new DateOnly(2000, 1, 2)));
            Assert.That(data.Address, Is.EqualTo("Hà Nội"));
            Assert.That(data.IssueDate, Is.EqualTo(new DateOnly(2021, 1, 3)));
        });
    }

    [Test]
    public void TryGetName_ValidCitizenId_ReturnsTrimmedName()
    {
        var valid = CitizenIdQrParser.TryGetName("001234567890|| Nguyễn Văn An |02012000|Nam|Hà Nội|03012021", out var name);
        Assert.That(valid, Is.True);
        Assert.That(name, Is.EqualTo("Nguyễn Văn An"));
    }

    [TestCase("", TestName = "RejectEmpty")]
    [TestCase("https://example.org", TestName = "RejectUnrelatedQr")]
    [TestCase("00123456789A||An|02012000|Nam|Hà Nội|03012021", TestName = "RejectInvalidId")]
    [TestCase("001234567890||An|32012000|Nam|Hà Nội|03012021", TestName = "RejectInvalidDate")]
    public void TryGetName_InvalidQr_DoesNotReturnName(string input)
    {
        Assert.That(CitizenIdQrParser.TryGetName(input, out var name), Is.False);
        Assert.That(name, Is.Empty);
    }
}
