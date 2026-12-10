using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Result of geocoding a listing address into map coordinates.
/// </summary>
public sealed record AddressGeocodeResult(
    bool IsSuccess,
    GeoCoordinate? Coordinate = null,
    string? ErrorMessage = null,
    bool IsNotFound = false)
{
    public static AddressGeocodeResult Success(GeoCoordinate coordinate) => new(true, coordinate);
    public static AddressGeocodeResult NotFound(string message) => new(false, null, message, IsNotFound: true);
    public static AddressGeocodeResult Failure(string message) => new(false, null, message);
}

/// <summary>
/// Outbound port for forward geocoding a composed listing address into coordinates.
/// Does not require device GPS permissions.
/// </summary>
public interface IAddressGeocodingService
{
    Task<AddressGeocodeResult> GeocodeAddressAsync(string addressQuery, CancellationToken cancellationToken = default);
}
