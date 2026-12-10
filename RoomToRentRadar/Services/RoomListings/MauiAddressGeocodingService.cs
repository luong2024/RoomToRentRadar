using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Default MAUI geocoding adapter backed by Microsoft.Maui.Devices.Sensors.Geocoding.
/// Requires no GPS permission and embeds no third-party API secrets.
/// </summary>
public sealed class MauiAddressGeocodingService : IAddressGeocodingService
{
    public async Task<AddressGeocodeResult> GeocodeAddressAsync(string addressQuery, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(addressQuery))
        {
            return AddressGeocodeResult.NotFound("Enter a complete address before locating on the map.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var query = addressQuery.Trim();
            var locations = await Geocoding.Default.GetLocationsAsync(query).WaitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var first = locations?.FirstOrDefault();
            if (first is null)
            {
                return AddressGeocodeResult.NotFound("No map location matched this address. You can place or drag the pin manually.");
            }

            var coordinate = new GeoCoordinate(first.Latitude, first.Longitude);
            if (!ListingLocation.IsValid(coordinate))
            {
                return AddressGeocodeResult.Failure("Received invalid coordinates from geocoding service. Please place the pin manually.");
            }

            return AddressGeocodeResult.Success(coordinate);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (FeatureNotSupportedException)
        {
            return AddressGeocodeResult.Failure("Address geocoding is not supported on this device. Please place the pin manually.");
        }
        catch (Exception)
        {
            return AddressGeocodeResult.Failure("Could not locate this address right now. You can retry or place the pin manually.");
        }
    }
}
