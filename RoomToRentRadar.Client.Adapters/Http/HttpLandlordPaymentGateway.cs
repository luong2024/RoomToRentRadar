using System.Globalization;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>Landlord deposit receipt gateway (US15, ADR-016, UC-56, BR-PAY-15).</summary>
public sealed class HttpLandlordPaymentGateway : ILandlordPaymentGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpLandlordPaymentGateway>? _logger;

    public HttpLandlordPaymentGateway(
        HttpClient httpClient,
        ILogger<HttpLandlordPaymentGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordDepositReceiptsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        var url = $"/api/landlord/payment-orders?pageNumber={pageNumber.ToString(CultureInfo.InvariantCulture)}" +
                  $"&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<PagedResult<LandlordDepositReceiptDto>>(response, _logger, ct);
    }
}
