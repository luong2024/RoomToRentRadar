using NUnit.Framework;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Mail;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class SmtpEmailSenderAdapterTests
{
    [Test]
    public async Task SendEmailVerificationOtpAsync_WhenNotConfigured_ThrowsEmailDeliveryException()
    {
        var settings = new MailSettings
        {
            SmtpHost = "smtp.gmail.com",
            SmtpPort = 587,
            Username = "",
            Password = "",
            FromAddress = ""
        };
        var adapter = new SmtpEmailSenderAdapter(settings);

        await Assert.ThatAsync(
            async () => await adapter.SendEmailVerificationOtpAsync("user@example.com", "User", "123456", 10, "en"),
            Throws.TypeOf<EmailDeliveryException>());
    }

    [Test]
    public void BuildVerificationMessage_RespectsLanguageAndContainsOtp()
    {
        var (viSubject, viBody) = SmtpEmailSenderAdapter.BuildVerificationMessage("An", "654321", 10, "vi");
        Assert.That(viSubject, Does.Contain("Mã xác thực"));
        Assert.That(viBody, Does.Contain("654321"));
        Assert.That(viBody, Does.Contain("10 phút"));

        var (enSubject, enBody) = SmtpEmailSenderAdapter.BuildVerificationMessage("An", "654321", 10, "en");
        Assert.That(enSubject, Does.Contain("verification code"));
        Assert.That(enBody, Does.Contain("654321"));
        Assert.That(enBody, Does.Contain("10 minutes"));
    }
}
