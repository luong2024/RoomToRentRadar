using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// SePay Payment Gateway IPN endpoint (UC-55, BR-PAY-09): reads the raw request bytes and the
/// <c>X-Secret-Key</c> header without model binding so authentication always runs before parsing.
/// </summary>
[ApiController]
[Route("api/webhooks/payments/sepay")]
[AllowAnonymous]
[EnableRateLimiting("payments-webhook")]
public sealed class SepayWebhookController : ControllerBase
{
    private const int MaxPayloadBytes = 64 * 1024;
    private const string SecretKeyHeaderName = "X-Secret-Key";

    private readonly IProcessSepayWebhookUseCase _processSepayWebhookUseCase;

    public SepayWebhookController(IProcessSepayWebhookUseCase processSepayWebhookUseCase)
    {
        ArgumentNullException.ThrowIfNull(processSepayWebhookUseCase);
        _processSepayWebhookUseCase = processSepayWebhookUseCase;
    }

    [HttpPost]
    [ProducesResponseType(typeof(SepayIpnAckDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<SepayIpnAckDto>> ReceiveSepayPaymentNotification(
        CancellationToken ct = default)
    {
        var rawBytes = await ReadRawBodyAsync(ct);
        var command = new ProcessSepayWebhookCommand(
            rawBytes,
            GetHeaderValue(SecretKeyHeaderName),
            CorrelationId: HttpContext?.TraceIdentifier);

        try
        {
            var acknowledgement = await _processSepayWebhookUseCase.ExecuteAsync(command, ct);
            return Ok(acknowledgement);
        }
        catch (InvalidTokenException)
        {
            return Unauthorized();
        }
    }

    private async Task<byte[]> ReadRawBodyAsync(CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var totalBytes = 0;

        while (true)
        {
            var bytesRead = await Request.Body.ReadAsync(chunk.AsMemory(), ct);
            if (bytesRead == 0)
            {
                break;
            }

            totalBytes += bytesRead;
            if (totalBytes > MaxPayloadBytes)
            {
                throw new DomainValidationException(
                    "Payment webhook payload is too large.",
                    ProblemCodes.ValidationFailed);
            }

            buffer.Write(chunk, 0, bytesRead);
        }

        return buffer.ToArray();
    }

    private string? GetHeaderValue(string headerName) =>
        Request.Headers.TryGetValue(headerName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
