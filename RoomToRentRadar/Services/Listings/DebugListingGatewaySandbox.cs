#if DEBUG
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Listings.Core;
using SkiaSharp;

namespace RoomToRentRadar.Services.Listings;

/// <summary>
/// DEBUG-only in-memory gateway for the listing editor (T08.1 plan §1.6): lets the full wizard run on
/// the emulator before the HTTP gateway (T08.7) exists. Never registered in DI or compiled in Release.
/// </summary>
internal sealed class DebugListingGatewaySandbox : IMyListingGateway
{
    private readonly bool _failFirstUpload;
    private int _uploads;
    private int _photoCounter;

    public DebugListingGatewaySandbox(bool failFirstUpload = false) => _failFirstUpload = failFirstUpload;

    public Task<PhotoUploadDto> UploadPhotoAsync(
        Stream content, string fileName, string contentType, PhotoKind kind, CancellationToken ct = default)
    {
        var attempt = Interlocked.Increment(ref _uploads);
        if (_failFirstUpload && attempt == 1)
        {
            return Task.FromException<PhotoUploadDto>(new IOException("Debug sandbox: simulated upload failure."));
        }

        var id = $"debug-photo-{Interlocked.Increment(ref _photoCounter)}";
        return Task.FromResult(kind == PhotoKind.Panorama
            ? new PhotoUploadDto(id, kind, string.Empty, string.Empty, 2000, 1000, 2048)
            : new PhotoUploadDto(id, kind, string.Empty, string.Empty, 1200, 800, 1024));
    }

    public Task DeletePhotoAsync(string photoId, CancellationToken ct = default) => Task.CompletedTask;

    public Task<PagedMyListings> ListMyListingsAsync(
        ListingStatus? status = null, int pageNumber = 1, int pageSize = 20, CancellationToken ct = default) =>
        Task.FromResult(new PagedMyListings([], 0, pageNumber, pageSize, new Dictionary<ListingStatus, int>()));

    public Task<MyListingDetailDto> GetMyListingAsync(string roomId, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, DummyRequest()));

    public Task<MyListingDetailDto> CreateListingAsync(UpsertListingRequest request, CancellationToken ct = default) =>
        Task.FromResult(Detail("debug-room-1", request));

    public Task<MyListingDetailDto> UpdateListingAsync(
        string roomId, UpsertListingRequest request, long expectedVersion, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, request));

    public Task<MyListingDetailDto> MarkListingRentedAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, DummyRequest()));

    public Task<MyListingDetailDto> MarkListingAvailableAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, DummyRequest()));

    public Task<MyListingDetailDto> UnpublishListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, DummyRequest()));

    public Task<MyListingDetailDto> RepublishListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        Task.FromResult(Detail(roomId, DummyRequest()));

    public Task<MyListingDetailDto> ResubmitListingAsync(string roomId, long expectedVersion, CancellationToken ct = default) =>
        Task.FromException<MyListingDetailDto>(
            new ApiException(
                "Debug sandbox: resubmitListing is deprecated.",
                HttpStatusCode.Conflict,
                ProblemCodes.InvalidStateTransition));

    public Task<HouseRulesDto> UpdateHouseRulesAsync(
        string roomId, UpdateHouseRulesRequest request, CancellationToken ct = default) =>
        Task.FromResult(new HouseRulesDto(
            request.QuietHoursStart, request.QuietHoursEnd, request.CurfewTime, request.GuestPolicy,
            request.GuestPolicyNote, request.CookingPolicy, request.ParkingAvailable, request.ParkingRules,
            request.PetsAllowed, request.SmokingAllowed, request.OtherRules, 1, DateTime.UtcNow));

    public Task<IReadOnlyList<HouseRulesDto>> ListHouseRulesVersionsAsync(
        string roomId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<HouseRulesDto>>([]);

    private static MyListingDetailDto Detail(string roomId, UpsertListingRequest request)
    {
        var now = DateTime.UtcNow;
        return new(roomId, ListingStatus.Available, null, false, true, false, 1, request, [], null,
            now, now, now);
    }

    private static UpsertListingRequest DummyRequest() => new(
        "Debug listing", null, RoomType.BoardingRoom, 1_000_000, 0, 20, null, Furnishing.Unfurnished, null,
        new AddressDto("1 Debug street", "Tân Thịnh", "TP. Thái Nguyên"),
        new GeoPointDto(21.5851, 105.8066),
        null, null, null, [], null);
}

/// <summary>DEBUG-only picker that answers with generated JPEG/PNG samples, replacing the device dialog.</summary>
internal sealed class DebugListingPhotoPickerService : IListingPhotoPickerService
{
    private readonly bool _includePanorama;
    private readonly string _folder = Path.Combine(FileSystem.CacheDirectory, "listing-debug-picks");

    public DebugListingPhotoPickerService(bool includePanorama) => _includePanorama = includePanorama;

    public Task<IReadOnlyList<PickedPhotoFile>> PickPhotosAsync(CancellationToken ct = default) =>
        Task.FromResult(DebugListingSampleGenerator.CreateSamples(_folder, _includePanorama));
}

/// <summary>DEBUG-only real PNG samples: three standard photos and an optional 2:1 panorama.</summary>
internal static class DebugListingSampleGenerator
{
    public static IReadOnlyList<PickedPhotoFile> CreateSamples(string folder, bool includePanorama)
    {
        Directory.CreateDirectory(folder);

        var samples = new List<PickedPhotoFile>
        {
            CreatePng(folder, "debug-bedroom.png", 1200, 800, new SKColor(0x4C, 0xB5, 0xAE)),
            CreatePng(folder, "debug-kitchen.png", 1200, 800, new SKColor(0x16, 0x3A, 0x5F)),
            CreatePng(folder, "debug-balcony.png", 1200, 800, new SKColor(0x25, 0x6D, 0x85))
        };

        if (includePanorama)
        {
            samples.Add(CreatePng(folder, "debug-panorama.png", 2000, 1000, new SKColor(0x5C, 0xE1, 0xD6)));
        }

        return samples;
    }

    private static PickedPhotoFile CreatePng(string folder, string name, int width, int height, SKColor color)
    {
        var path = Path.Combine(folder, $"{Guid.NewGuid():N}-{name}");
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(color);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 80);
        using (var stream = File.Create(path))
        {
            data.SaveTo(stream);
        }

        return new PickedPhotoFile(path, name, "image/png", new FileInfo(path).Length, width, height);
    }
}
#endif
