using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Infrastructure.Payments;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Api.Features.Payments;

/// <summary>The server's SePay IPN webhook acknowledgement body.</summary>
public sealed record SePayIpnResponse(bool Success, string Status, string Message);

/// <summary>
/// Public SePay Payment Gateway callbacks. The IPN webhook is the primary state-changing
/// callback; the browser return (<c>result=success</c>) also performs best-effort
/// server-to-server verification against SePay's <c>GET /v1/order/detail/{txnRef}</c> API
/// before redirecting into the app, never trusting the query string alone.
/// </summary>
[ApiController]
[Route("api/v1/payments/sepay")]
public sealed class SePayCallbacksController(
    IPaymentCallbackUseCase paymentCallbackUseCase,
    IPaymentIpnVerifier paymentIpnVerifier,
    SePayOptions sePayOptions,
    IHostEnvironment hostEnvironment) : ControllerBase
{
    public const string SecretKeyHeaderName = "X-Secret-Key";
    private const long MaximumIpnBodyBytes = 64 * 1024;

    [HttpGet("return")]
    [EnableRateLimiting(PaymentsCallbackRateLimitPolicy.Name)]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<IActionResult> Return(
        [FromQuery(Name = "booking_id")] string? bookingIdRaw,
        [FromQuery(Name = "result")] string? result,
        CancellationToken cancellationToken)
    {
        if (!IsSecureCallbackTransport())
        {
            return this.ToProblemResult(PaymentProblemFactory.InsecureCallbackProblem());
        }

        if (!Guid.TryParse(bookingIdRaw, out var bookingId) || bookingId == Guid.Empty)
        {
            return Redirect(QueryHelpers.AddQueryString(sePayOptions.AppReturnUrl, "result", "invalid"));
        }

        var returnResult = await paymentCallbackUseCase.HandleReturnAsync(
            bookingId,
            result,
            cancellationToken);

        var target = returnResult.BookingId is { } validBookingId
            ? QueryHelpers.AddQueryString(sePayOptions.AppReturnUrl, new Dictionary<string, string?>
            {
                ["booking_id"] = validBookingId.ToString(),
                ["result"] = returnResult.Result
            })
            : QueryHelpers.AddQueryString(sePayOptions.AppReturnUrl, "result", "invalid");
        return Redirect(target);
    }

    [HttpPost("ipn")]
    [EnableRateLimiting(PaymentsCallbackRateLimitPolicy.Name)]
    [RequestSizeLimit(MaximumIpnBodyBytes)]
    [ProducesResponseType(typeof(SePayIpnResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    public async Task<ActionResult<SePayIpnResponse>> Ipn(CancellationToken cancellationToken)
    {
        if (!IsSecureCallbackTransport())
        {
            return this.ToProblemResult(PaymentProblemFactory.InsecureCallbackProblem());
        }

        var providedSecretKey = Request.Headers[SecretKeyHeaderName].FirstOrDefault();
        if (!paymentIpnVerifier.TryVerifySecretKey(providedSecretKey))
        {
            return this.ToProblemResult(PaymentProblemFactory.InvalidIpnSecretProblem());
        }

        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync(cancellationToken);

        var ipnResult = await paymentCallbackUseCase.HandleIpnAsync(
            providedSecretKey,
            rawBody,
            cancellationToken);

        return ipnResult.Outcome switch
        {
            PaymentIpnOutcome.InvalidSecret =>
                this.ToProblemResult(PaymentProblemFactory.InvalidIpnSecretProblem()),
            PaymentIpnOutcome.InvalidPayload =>
                this.ToProblemResult(PaymentProblemFactory.InvalidIpnPayloadProblem()),
            PaymentIpnOutcome.Confirmed =>
                Ok(new SePayIpnResponse(true, "confirmed", ipnResult.Message)),
            PaymentIpnOutcome.AlreadyConfirmed =>
                Ok(new SePayIpnResponse(true, "already_confirmed", ipnResult.Message)),
            PaymentIpnOutcome.PaidAfterTerminal =>
                Ok(new SePayIpnResponse(true, "paid_after_terminal", ipnResult.Message)),
            PaymentIpnOutcome.OrderNotFound =>
                Ok(new SePayIpnResponse(true, "order_not_found", ipnResult.Message)),
            PaymentIpnOutcome.AmountMismatch =>
                Ok(new SePayIpnResponse(true, "amount_mismatch", ipnResult.Message)),
            PaymentIpnOutcome.Ignored =>
                Ok(new SePayIpnResponse(true, "ignored", ipnResult.Message)),
            _ => throw new ArgumentOutOfRangeException(nameof(ipnResult.Outcome), ipnResult.Outcome, null)
        };
    }

    private bool IsSecureCallbackTransport()
        => Request.IsHttps || hostEnvironment.IsDevelopment();
}
