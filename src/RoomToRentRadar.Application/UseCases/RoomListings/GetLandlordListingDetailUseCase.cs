namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

public sealed class GetLandlordListingDetailUseCase : IGetLandlordListingDetailUseCase
{
    private readonly IRoomReader _roomReader;
    private readonly IRoomPhotoRepository? _photoRepository;

    public GetLandlordListingDetailUseCase(IRoomReader roomReader, IRoomPhotoRepository? photoRepository = null)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _photoRepository = photoRepository;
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

        var images = _photoRepository is null
            ? []
            : await _photoRepository.GetByRoomIdAsync(room.Id, cancellationToken);
        return LandlordListingMapper.ToDetail(room) with
        {
            Images = room.ImageUrls
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Select((url, index) => new LandlordListingImage(
                    $"listing-image-{index}", url, false, index == 0, index))
                .Concat(images
                    .Where(image => image.Is360)
                    .OrderBy(image => image.DisplayOrder)
                    .Select(image => new LandlordListingImage(
                        image.Id,
                        image.Url,
                        image.Is360,
                        image.IsCover,
                        room.ImageUrls.Count + image.DisplayOrder)))
                .GroupBy(image => image.Url, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList()
        };
    }
}
