using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Public payment browser endpoints (UC-54, BR-PAY-05/06): signed checkout launcher HTML and the
/// UX-only return deep-link page. Neither action exposes secrets; the return page never mutates state.
/// </summary>
[ApiController]
[Route("api/payments")]
[AllowAnonymous]
public sealed class PaymentCheckoutLauncherController : ControllerBase
{
    private const string DefaultCheckoutOrigin = "https://pay-sandbox.sepay.vn";
    private const string CheckoutInitUrlKey = "Payments:CheckoutInitUrl";
    private const string HtmlContentType = "text/html; charset=utf-8";
    private const string ProblemJsonContentType = "application/problem+json";
    private const string DeepLinkBase = "roomtorentradar://payments/return";

    private readonly IRenderPaymentCheckoutFormUseCase _renderPaymentCheckoutFormUseCase;
    private readonly IConfiguration _configuration;

    public PaymentCheckoutLauncherController(
        IRenderPaymentCheckoutFormUseCase renderPaymentCheckoutFormUseCase,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(renderPaymentCheckoutFormUseCase);
        ArgumentNullException.ThrowIfNull(configuration);

        _renderPaymentCheckoutFormUseCase = renderPaymentCheckoutFormUseCase;
        _configuration = configuration;
    }

    [HttpGet("checkout/{launchToken}")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> LaunchPaymentCheckout(
        [FromRoute] string launchToken,
        CancellationToken ct = default)
    {
        try
        {
            var form = await _renderPaymentCheckoutFormUseCase.ExecuteAsync(
                new RenderPaymentCheckoutFormQuery(
                    launchToken,
                    PaymentPublicBaseUrlHelper.Resolve(_configuration, HttpContext)),
                ct);

            SetNoStoreHeaders(form.FormActionOrigin);
            return Content(form.Html, HtmlContentType);
        }
        catch (PaymentLaunchTokenInvalidException exception)
        {
            SetNoStoreHeaders(ResolveCheckoutOrigin());

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Not Found",
                Detail = exception.Message,
                Instance = HttpContext?.Request.Path
            };
            problem.Extensions["errorCode"] = ProblemCodes.PaymentLaunchTokenInvalid;

            return new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status404NotFound,
                ContentTypes = { ProblemJsonContentType }
            };
        }
    }

    [HttpGet("return")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK)]
    public IActionResult HandlePaymentReturn([FromQuery] string? orderId = null)
    {
        var encodedDeepLink = WebUtility.HtmlEncode(BuildDeepLink(orderId));
        var html =
            "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n" +
            $"<meta http-equiv=\"refresh\" content=\"0;url={encodedDeepLink}\">\n" +
            "<title>Returning to RoomToRentRadar...</title>\n</head>\n<body>\n" +
            $"<p><a href=\"{encodedDeepLink}\">Open RoomToRentRadar</a></p>\n" +
            "</body>\n</html>";

        Response.Headers.CacheControl = "no-store";
        return Content(html, HtmlContentType);
    }

    private void SetNoStoreHeaders(string formActionOrigin)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["Content-Security-Policy"] =
            $"default-src 'none'; script-src 'unsafe-inline'; form-action {formActionOrigin}; base-uri 'none'; frame-ancestors 'none'";
    }

    private string ResolveCheckoutOrigin()
    {
        var configured = _configuration[CheckoutInitUrlKey];
        var raw = string.IsNullOrWhiteSpace(configured) ? DefaultCheckoutOrigin : configured.Trim();
        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.GetLeftPart(UriPartial.Authority);
        }

        return DefaultCheckoutOrigin;
    }

    private static string BuildDeepLink(string? orderId)
    {
        var trimmed = orderId?.Trim();
        return string.IsNullOrEmpty(trimmed)
            ? DeepLinkBase
            : $"{DeepLinkBase}?orderId={Uri.EscapeDataString(trimmed)}";
    }
}
