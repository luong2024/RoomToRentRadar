using System.Net;
using System.Text;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: launchPaymentCheckout</c> (UC-54, BR-PAY-05, D6): public launcher endpoint (no payer
/// eligibility). Validates the hashed 43-char launch token and TTL, marks the first GET Launched and advances
/// the order to <c>Pending</c>; idempotent reloads within TTL re-render without a Version bump. A provider
/// outage propagates (503) and rolls back the launch-state update.
/// </summary>
public sealed class RenderPaymentCheckoutFormUseCase : IRenderPaymentCheckoutFormUseCase
{
    private const string ReturnPath = "/api/payments/return?orderId=";

    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IClock _clock;

    public RenderPaymentCheckoutFormUseCase(
        IPaymentOrderRepository paymentOrderRepository,
        IUnitOfWork unitOfWork,
        IPaymentProviderPort paymentProvider,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(clock);

        _paymentOrderRepository = paymentOrderRepository;
        _unitOfWork = unitOfWork;
        _paymentProvider = paymentProvider;
        _clock = clock;
    }

    public async Task<RenderedCheckoutFormResult> ExecuteAsync(
        RenderPaymentCheckoutFormQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!PaymentLaunchTokenService.IsValidTokenFormat(query.LaunchToken))
        {
            throw new PaymentLaunchTokenInvalidException();
        }

        var launchTokenHash = PaymentLaunchTokenService.HashToken(query.LaunchToken);
        RenderedCheckoutFormResult? result = null;
        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                result = await RenderInsideTransactionAsync(query, launchTokenHash, innerCt).ConfigureAwait(false);
            },
            ct).ConfigureAwait(false);

        return result
            ?? throw new InvalidOperationException("Checkout form rendering finished without a result.");
    }

    private async Task<RenderedCheckoutFormResult> RenderInsideTransactionAsync(
        RenderPaymentCheckoutFormQuery query,
        string launchTokenHash,
        CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var order = await _paymentOrderRepository
            .GetByLaunchTokenHashAsync(launchTokenHash, ct)
            .ConfigureAwait(false)
            ?? throw new PaymentLaunchTokenInvalidException();
        var attempt = order.Attempts.FirstOrDefault(
            candidate => string.Equals(candidate.LaunchTokenHash, launchTokenHash, StringComparison.Ordinal))
            ?? throw new PaymentLaunchTokenInvalidException();

        if (attempt.LaunchTokenExpiresAtUtc is not { } tokenExpiresAtUtc ||
            now > tokenExpiresAtUtc ||
            order.Status is not (PaymentOrderStatus.Created or PaymentOrderStatus.Pending) ||
            now >= order.ExpiresAtUtc ||
            attempt.Status is not (PaymentAttemptStatus.Initiated or PaymentAttemptStatus.Launched))
        {
            throw new PaymentLaunchTokenInvalidException();
        }

        if (order.MarkAttemptLaunched(attempt.Id, now))
        {
            await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        }

        var returnUrl = new Uri(
            $"{NormalizePublicBaseUrl(query.PublicBaseUrl)}{ReturnPath}{order.Id}",
            UriKind.Absolute);
        var form = _paymentProvider.BuildSignedCheckoutForm(
            new PaymentCheckoutFormBuildRequest(
                order.Id,
                attempt.AttemptNumber,
                attempt.ProviderOrderRef,
                order.AmountVnd,
                order.Currency,
                returnUrl));
        return new RenderedCheckoutFormResult(BuildAutoSubmitHtml(form), form.FormActionOrigin);
    }

    private static string NormalizePublicBaseUrl(string? publicBaseUrl)
    {
        var normalized = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? PaymentLaunchTokenService.DefaultPublicBaseUrl
            : publicBaseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainValidationException(
                "PublicBaseUrl must be an absolute http(s) URL.",
                ProblemCodes.ValidationFailed);
        }

        return normalized;
    }

    private static string BuildAutoSubmitHtml(PaymentSignedCheckoutForm form)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
        html.Append("<title>Redirecting to payment...</title>\n</head>\n<body>\n");
        html.Append("<form method=\"post\" action=\"")
            .Append(WebUtility.HtmlEncode(form.FormActionUrl.AbsoluteUri))
            .Append("\">\n");
        foreach (var field in form.FormFields)
        {
            html.Append("<input type=\"hidden\" name=\"")
                .Append(WebUtility.HtmlEncode(field.Key))
                .Append("\" value=\"")
                .Append(WebUtility.HtmlEncode(field.Value))
                .Append("\">\n");
        }

        html.Append("<button type=\"submit\">Continue to payment</button>\n</form>\n");
        html.Append("<script>document.forms[0].submit();</script>\n</body>\n</html>");
        return html.ToString();
    }
}
