using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

namespace RoomToRentRadar.Client.Adapters.Http;

/// <summary>HTTP client gateway for the read-only address catalog (<c>/api/addresses/*</c>, T08.9, BR-ADDR-01..03).</summary>
public sealed class HttpAddressCatalogGateway : IAddressCatalogGateway
{
    private const string ProvincesRoute = "/api/addresses/provinces";
    private const string WardsRoute = "/api/addresses/wards";
    private const string HamletsRoute = "/api/addresses/hamlets";
    private const string CatalogVersionRoute = "/api/addresses/catalog-version";

    private readonly HttpClient _httpClient;
    private readonly ILogger<HttpAddressCatalogGateway>? _logger;

    public HttpAddressCatalogGateway(HttpClient httpClient, ILogger<HttpAddressCatalogGateway>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AddressProvinceDto>> ListProvincesAsync(
        bool onlyListingSupported,
        CancellationToken ct = default)
    {
        var url = $"{ProvincesRoute}?onlyListingSupported={onlyListingSupported.ToString().ToLowerInvariant()}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<List<AddressProvinceDto>>(response, _logger, ct);
    }

    public async Task<IReadOnlyList<AddressWardDto>> ListWardsAsync(string provinceId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provinceId);

        var url = $"{WardsRoute}?provinceId={Uri.EscapeDataString(provinceId)}";
        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<List<AddressWardDto>>(response, _logger, ct);
    }

    public async Task<IReadOnlyList<AddressHamletDto>> ListHamletsAsync(
        string wardId,
        AddressSubdivisionKind? kind,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wardId);

        var url = $"{HamletsRoute}?wardId={Uri.EscapeDataString(wardId)}";
        if (kind.HasValue)
        {
            url += $"&kind={kind.Value}";
        }

        using var response = await _httpClient.GetAsync(url, ct);
        return await ApiResponseReader.ReadAsync<List<AddressHamletDto>>(response, _logger, ct);
    }

    public async Task<AddressCatalogVersionDto> GetCatalogVersionAsync(CancellationToken ct = default)
    {
        using var response = await _httpClient.GetAsync(CatalogVersionRoute, ct);
        return await ApiResponseReader.ReadAsync<AddressCatalogVersionDto>(response, _logger, ct);
    }
}
