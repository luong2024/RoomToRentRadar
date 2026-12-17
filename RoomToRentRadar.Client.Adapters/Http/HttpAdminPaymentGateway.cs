using System.Globalization;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>
/// Admin payment review gateway (US15, ADR-016, UC-57).
/// Sends a strong If-Match header on review resolution (ADR-012).
/// </summary>
public sealed class HttpAdminPaymentGateway : IAdminPaymentGateway
{
    private const string IfMatchHeaderName = "If-Match";
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpAdminPaymentGateway>? _logger;

    public HttpAdminPaymentGateway(HttpClient httpClient, ILogger<HttpAdminPaymentGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PagedResult<AdminPaymentOrderSummaryDto>> ListAdminPaymentOrdersAsync(
        PaymentOrderStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var statusFilter = status.HasValue
            ? $"status={Uri.EscapeDataString(status.Value.ToString())}&"
            : string.Empty;
        var url = $"/api/admin/payment-orders?{statusFilter}pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<AdminPaymentOrderSummaryDto>>(response, _logger, ct);
    }

    public async Task<AdminPaymentOrderDetailDto> GetAdminPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, BuildOrderUrl(paymentOrderId));
        return await SendDetailAsync(httpRequest, ct);
    }

    public async Task<AdminPaymentOrderDetailDto> ResolvePaymentOrderReviewAsync(
        string paymentOrderId,
        ResolvePaymentReviewRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);
        ArgumentNullException.ThrowIfNull(request);

        using var httpRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"{BuildOrderUrl(paymentOrderId)}/resolve-review");
        httpRequest.Headers.TryAddWithoutValidation(
            IfMatchHeaderName,
            PaymentGatewayEtagHelper.FormatIfMatch(expectedVersion));
        httpRequest.Content = JsonContent.Create(request, options: ApiResponseReader.JsonOptions);
        return await SendDetailAsync(httpRequest, ct);
    }

    private async Task<AdminPaymentOrderDetailDto> SendDetailAsync(
        HttpRequestMessage request,
        CancellationToken ct)
    {
        using var response = await _httpClient.SendAsync(request, ct);
        var detail = await ApiResponseReader.ReadAsync<AdminPaymentOrderDetailDto>(response, _logger, ct);
        return detail with { EtagVersion = PaymentGatewayEtagHelper.TryReadVersion(response) };
    }

    private static string BuildOrderUrl(string paymentOrderId) =>
        $"/api/admin/payment-orders/{Uri.EscapeDataString(paymentOrderId.Trim())}";
}
