#if DEBUG
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadar.Services.Media;

/// <summary>
/// Debug-only room source used by the UiCatalog harness; registered by MauiProgram only in DEBUG.
/// </summary>
internal sealed class DebugRoomGallerySource : IDebugGalleryRoomSource
{
    private readonly Dictionary<string, RoomDetailDto> _rooms = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<RoomDetailDto?> TryGetRoomAsync(string roomId, CancellationToken cancellationToken = default)
    {
        switch (roomId)
        {
            case "debug-gallery-mixed":
                return await GetOrCreateAsync(roomId, async () =>
                    CreateRoom(roomId, "Debug gallery · 10 photos + 360° view", await DebugGallerySampleGenerator.CreateMixedPhotosAsync())).ConfigureAwait(false);

            case "debug-gallery-empty":
                return await GetOrCreateAsync(roomId, () => Task.FromResult(
                    CreateRoom(roomId, "Debug gallery · no photos", Array.Empty<PhotoDto>()))).ConfigureAwait(false);

            case "debug-gallery-broken":
                return await GetOrCreateAsync(roomId, async () =>
                    CreateRoom(roomId, "Debug gallery · broken panorama", await DebugGallerySampleGenerator.CreateBrokenPanoramaPhotosAsync())).ConfigureAwait(false);

            case "debug-gallery-offline":
                throw new HttpRequestException("Simulated offline (debug gallery).");

            case "debug-gallery-error":
                throw new InvalidOperationException("Simulated gallery error (debug).");

            default:
                return null;
        }
    }

    private async Task<RoomDetailDto> GetOrCreateAsync(string roomId, Func<Task<RoomDetailDto>> factory)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_rooms.TryGetValue(roomId, out var existing))
            {
                return existing;
            }

            var room = await factory().ConfigureAwait(false);
            _rooms[roomId] = room;
            return room;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static RoomDetailDto CreateRoom(string roomId, string title, IReadOnlyList<PhotoDto> photos) =>
        new(
            Id: roomId,
            Title: title,
            Description: "Debug sample for the photo gallery and 360° viewer.",
            RoomType: RoomType.BoardingRoom,
            Status: ListingStatus.Available,
            IsVerified: true,
            MonthlyRentVnd: 2_500_000,
            DepositVnd: 2_500_000,
            AreaM2: 25,
            MaxOccupants: 2,
            Furnishing: Furnishing.Full,
            AvailableFrom: DateOnly.FromDateTime(DateTime.UtcNow),
            Address: new AddressDto("18 Z115", "Quyết Thắng"),
            Location: new GeoPointDto(21.5851, 105.8066),
            DistanceKm: 0.35,
            Utilities: new UtilitiesView(3_500, 25_000, WaterPriceUnit.PerCubicMeter, 100_000, 50_000, null, 2_675_000),
            Amenities: [Amenity.Wifi, Amenity.AirConditioner, Amenity.WaterHeater, Amenity.PrivateBathroom, Amenity.Window],
            Safety: new SafetyDto(4, true, [SafetyFeature.Cctv, SafetyFeature.SecureEntrance, SafetyFeature.FireSafety, SafetyFeature.OwnerOrGuardOnSite]),
            HouseRules: new HouseRulesDto("23:00", "06:00", null, GuestPolicy.DaytimeOnly, null, CookingPolicy.SharedKitchenOnly, true, null, false, false, null, 1, DateTime.UtcNow),
            Photos: photos,
            Landlord: new LandlordContactDto("debug-landlord", "Debug Landlord", true, DateTime.UtcNow.AddYears(-1), null, null),
            IsFavourite: false,
            PublishedAtUtc: DateTime.UtcNow.AddDays(-10),
            LastUpdatedAtUtc: DateTime.UtcNow.AddDays(-1));
}
#endif
