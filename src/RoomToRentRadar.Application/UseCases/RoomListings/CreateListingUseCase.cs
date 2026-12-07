namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Options;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

public sealed class CreateListingUseCase : ICreateListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IListingImageStorageService _imageStorage;
    private readonly IAdministrativeDivisionCatalog _divisionCatalog;
    private readonly ListingValidationOptions _validationOptions;

    public CreateListingUseCase(
        IRoomRepository roomRepository,
        IListingImageStorageService imageStorage,
        IAdministrativeDivisionCatalog divisionCatalog,
        ListingValidationOptions? validationOptions = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _imageStorage = imageStorage ?? throw new ArgumentNullException(nameof(imageStorage));
        _divisionCatalog = divisionCatalog ?? throw new ArgumentNullException(nameof(divisionCatalog));
        _validationOptions = validationOptions ?? new ListingValidationOptions();
    }

    public async Task<ListingWriteResult> ExecuteAsync(Guid ownerId, ListingWriteRequest request, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty) throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        var location = ListingRequestValidator.ValidateBaseAndPhotos(
            request,
            requireNewPhotos: true,
            isCreate: true,
            _validationOptions);

        var id = Guid.NewGuid().ToString("N");
        var now = DateTime.UtcNow;
        var campusId = string.IsNullOrWhiteSpace(request.CampusId)
            ? ListingRequestValidator.DefaultCampusId
            : request.CampusId.Trim();

        var room = new Room
        {
            Id = id,
            CampusId = campusId,
            LandlordId = ownerId,
            Title = request.Title!.Trim(),
            Price = request.MonthlyRentVnd,
            Deposit = request.DepositVnd,
            Area = request.AreaM2,
            RoomType = request.RoomType!,
            Description = request.Description?.Trim() ?? string.Empty,
            IsVerified = false,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Pending,
            ModerationStatus = ModerationStatus.Pending,
            CreatedAt = now,
            LastUpdatedDate = now
        };

        // Validate and apply all extended fields before uploading photos.
        ListingFieldMerger.ApplyForCreate(room, request, location, _divisionCatalog, _validationOptions);

        var storedUrls = new List<string>();
        try
        {
            foreach (var photo in request.Photos)
            {
                await using var content = photo.OpenReadStream();
                storedUrls.Add(await _imageStorage.StoreAsync(ownerId, id, content, photo.FileName, photo.ContentType, photo.Length, cancellationToken));
            }

            room.ImageUrls = storedUrls.ToList();
            room.ThumbnailUrl = storedUrls.FirstOrDefault();

            await _roomRepository.CreateAsync(room, cancellationToken);
            return new ListingWriteResult(id, room.Status.ToString(), room.ImageUrls, location);
        }
        catch
        {
            await ListingImageCleanup.DeleteBestEffortAsync(_imageStorage, storedUrls, cancellationToken);
            throw;
        }
    }
}

internal static class ListingImageCleanup
{
    public static async Task DeleteBestEffortAsync(IListingImageStorageService storage, IEnumerable<string> urls, CancellationToken cancellationToken)
    {
        foreach (var url in urls)
        {
            try { await storage.DeleteAsync(url, CancellationToken.None); }
            catch { /* Best-effort compensation; storage reconciliation can remove an orphan later. */ }
        }
    }
}
