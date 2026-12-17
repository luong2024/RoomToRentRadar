using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Payer payment order gateway: create, list, get, retry attempt and cancel (US15, ADR-016).
/// Sends Idempotency-Key on creation and strong If-Match on mutations (ADR-012).
/// </summary>
public sealed class HttpPaymentGateway : IPaymentGateway
{
    private const string IdempotencyKeyHeaderName = "Idempotency-Key";
    private const string IfMatchHeaderName = "If-Match";
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpPaymentGateway>? _logger;

    public HttpPaymentGateway(HttpClient httpClient, ILogger<HttpPaymentGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PaymentOrderDetailDto> CreatePaymentOrderAsync(
        CreatePaymentOrderRequest request,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/me/payment-orders");
        httpRequest.Headers.TryAddWithoutValidation(IdempotencyKeyHeaderName, idempotencyKey.Trim());
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendDetailAsync(httpRequest, ct);
    }

    public async Task<PagedResult<PaymentOrderSummaryDto>> ListMyPaymentOrdersAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var url = $"/api/me/payment-orders?pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<PaymentOrderSummaryDto>>(response, _logger, ct);
    }

    public async Task<PaymentOrderDetailDto> GetMyPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, BuildOrderUrl(paymentOrderId));
        return await SendDetailAsync(httpRequest, ct);
    }

    public async Task<PaymentOrderDetailDto> CreatePaymentAttemptAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        using var httpRequest = CreateIfMatchRequest($"{BuildOrderUrl(paymentOrderId)}/attempts", expectedVersion);
        return await SendDetailAsync(httpRequest, ct);
    }

    public async Task<PaymentOrderDetailDto> CancelPaymentOrderAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        using var httpRequest = CreateIfMatchRequest($"{BuildOrderUrl(paymentOrderId)}/cancel", expectedVersion);
        return await SendDetailAsync(httpRequest, ct);
    }

    private async Task<PaymentOrderDetailDto> SendDetailAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _httpClient.SendAsync(request, ct);
        var detail = await ApiResponseReader.ReadAsync<PaymentOrderDetailDto>(response, _logger, ct);
        return detail with { EtagVersion = PaymentGatewayEtagHelper.TryReadVersion(response) };
    }

    private static HttpRequestMessage CreateIfMatchRequest(string url, long expectedVersion)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation(IfMatchHeaderName, PaymentGatewayEtagHelper.FormatIfMatch(expectedVersion));
        return request;
    }

    private static string BuildOrderUrl(string paymentOrderId) =>
        $"/api/me/payment-orders/{Uri.EscapeDataString(paymentOrderId.Trim())}";
}
