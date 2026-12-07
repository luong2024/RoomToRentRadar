namespace RoomToRentRadar.Application.UseCases.RoomListings;

using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

public sealed class GetLandlordListingDetailUseCase : IGetLandlordListingDetailUseCase
{
    private readonly IRoomReader _roomReader;

    public GetLandlordListingDetailUseCase(IRoomReader roomReader)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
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

        return LandlordListingMapper.ToDetail(room);
    }
}
