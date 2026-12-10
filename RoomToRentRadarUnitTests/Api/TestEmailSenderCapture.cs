using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// Test-only in-memory capture of sent verification OTPs (lives strictly in RoomToRentRadarUnitTests).
/// </summary>
public sealed class TestEmailSenderCapture : IEmailSenderPort
{
    private readonly ConcurrentDictionary<string, string> _latestOtpByEmail = new(StringComparer.OrdinalIgnoreCase);

    public bool FailNextSend { get; set; }
    public int SendCount => _sendCount;
    private int _sendCount;

    public Task SendEmailVerificationOtpAsync(
        string recipientEmail,
        string recipientFullName,
        string otpCode,
        int expiresInMinutes,
        string preferredLanguage,
        CancellationToken ct = default)
    {
        if (FailNextSend)
        {
            FailNextSend = false;
            throw new RoomToRentRadar.Domain.Exceptions.EmailDeliveryException("Simulated SMTP failure.");
        }

        Interlocked.Increment(ref _sendCount);
        _latestOtpByEmail[recipientEmail.Trim()] = otpCode;
        return Task.CompletedTask;
    }

    public string GetRequiredOtp(string email)
    {
        if (_latestOtpByEmail.TryGetValue(email.Trim(), out var code))
        {
            return code;
        }

        throw new InvalidOperationException($"No OTP was captured for '{email}'.");
    }

    public static void Register(IServiceCollection services, TestEmailSenderCapture capture)
    {
        services.RemoveAll<IEmailSenderPort>();
        services.AddSingleton<IEmailSenderPort>(capture);
    }
}
