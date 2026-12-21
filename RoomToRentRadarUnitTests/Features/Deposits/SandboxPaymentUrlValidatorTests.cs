using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadarUnitTests.Features.Deposits;

[TestFixture]
public sealed class SandboxPaymentUrlValidatorTests
{
    private SandboxPaymentUrlValidator _validator = null!;

    [SetUp]
    public void SetUp()
    {
        _validator = new SandboxPaymentUrlValidator();
    }

    [Test]
    public void TryValidate_ValidMoMoSandboxHttpsUrl_ReturnsTrue()
    {
        var valid = _validator.TryValidate(
            "https://test-payment.momo.vn/v2/gateway/pay?t=sandbox-token-123",
            out var uri,
            out var reason);

        Assert.Multiple(() =>
        {
            Assert.That(valid, Is.True);
            Assert.That(uri, Is.Not.Null);
            Assert.That(uri!.Host, Is.EqualTo("test-payment.momo.vn"));
            Assert.That(reason, Is.Null);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("/relative/path")]
    [TestCase("http://test-payment.momo.vn/v2/gateway/pay?t=1")]
    [TestCase("https://payment.momo.vn/v2/gateway/pay?t=prod-blocked")]
    [TestCase("https://evil.example.com/v2/gateway/pay?t=phishing")]
    [TestCase("https://test-payment.momo.vn.evil.com/pay")]
    [TestCase("https://user:secret@test-payment.momo.vn/v2/gateway/pay")]
    [TestCase("https://test-payment.momo.vn:8443/v2/gateway/pay")]
    [TestCase("javascript:alert(1)")]
    [TestCase("file:///C:/Windows/win.ini")]
    public void TryValidate_DisallowedOrUnsafeUrl_ReturnsFalse(string? rawUrl)
    {
        var valid = _validator.TryValidate(rawUrl, out var uri, out var reason);

        Assert.Multiple(() =>
        {
            Assert.That(valid, Is.False);
            Assert.That(uri, Is.Null);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
        });
    }
}
