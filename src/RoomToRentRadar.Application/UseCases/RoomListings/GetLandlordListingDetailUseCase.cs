namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

public sealed class GetLandlordListingDetailUseCase : IGetLandlordListingDetailUseCase
{
    private readonly IRoomReader _roomReader;
    private readonly IAdministrativeDivisionCatalog _divisionCatalog;
    private readonly IListingGallerySyncService? _gallerySyncService;

    public GetLandlordListingDetailUseCase(
        IRoomReader roomReader,
        IAdministrativeDivisionCatalog divisionCatalog,
        IListingGallerySyncService? gallerySyncService = null)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _divisionCatalog = divisionCatalog ?? throw new ArgumentNullException(nameof(divisionCatalog));
        _gallerySyncService = gallerySyncService;
    }

    public async Task<LandlordListingDetail> ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default)
    {
        if (ownerId == Guid.Empty)
        {
            throw new RequestValidationException("ownerId", "A valid landlord identity is required.");
        }

        if (string.IsNullOrWhiteSpace(listingId))
        {
            throw new NotFoundException("Listing was not found.");
        }

        var room = await _roomReader.GetByIdAsync(listingId.Trim(), cancellationToken);
        if (room is null || room.LandlordId != ownerId)
        {
            throw new NotFoundException("Listing was not found.");
        }

        var galleryPhotos = _gallerySyncService is not null
            ? await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken)
            : null;

        return LandlordListingMapper.ToDetail(room, _divisionCatalog, galleryPhotos);
    }
}
