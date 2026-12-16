using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

/// <summary>
/// Inbound payment provider webhook/IPN receiver (US21 / T21.1).
/// Intentionally does not use Student JWT authentication; authenticates every payload
/// strictly via cryptographic provider signature verification inside the payment gateway adapter.
/// </summary>
[ApiController]
[Route("api/v1/payments")]
[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PaymentWebhooksController : ControllerBase
{
    private const long MaxWebhookBodyBytes = 64 * 1024;

    private readonly IProcessDepositWebhookUseCase _webhookUseCase;

    public PaymentWebhooksController(IProcessDepositWebhookUseCase webhookUseCase)
    {
        _webhookUseCase = webhookUseCase ?? throw new ArgumentNullException(nameof(webhookUseCase));
    }

    [HttpPost("{provider}/webhook")]
    [EnableRateLimiting(DepositRateLimitingPolicies.PaymentWebhook)]
    [RequestSizeLimit(MaxWebhookBodyBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ReceiveWebhook(
        string provider,
        CancellationToken cancellationToken)
    {
        string rawBody;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            rawBody = await reader.ReadToEndAsync(cancellationToken);
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in Request.Headers)
        {
            if (string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Cookie", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[header.Key] = header.Value.ToString();
        }

        await _webhookUseCase.ExecuteAsync(
            new ProcessDepositWebhookCommand(
                Provider: provider,
                RawBody: rawBody,
                Headers: headers),
            cancellationToken);

        // MoMo API v2 IPN acknowledgement standard: HTTP 204 No Content.
        return NoContent();
    }
}
