using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary><c>operationId: markListingAvailable</c> (UC-33, BR-LST-04): Rented → Available.</summary>
public sealed class MarkListingAvailableUseCase : IMarkListingAvailableUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPhotoStoragePort _storage;
    private readonly IUserRepository _userRepository;
    private readonly IClock _clock;

    public MarkListingAvailableUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUnitOfWork unitOfWork,
        IPhotoStoragePort storage,
        IUserRepository userRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _unitOfWork = unitOfWork;
        _storage = storage;
        _userRepository = userRepository;
        _clock = clock;
    }

    public async Task<MyListingDetailDto> ExecuteAsync(
        TransitionMyListingCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // BR-AUTH-03 / C19: mark-available puts the listing back on the public feed, so a stale JWT
        // must not bypass an Admin lock or unverification.
        await LandlordPublishGuard
            .EnsureVerifiedPublisherAsync(command.LandlordId, _userRepository, _clock.UtcNow, ct)
            .ConfigureAwait(false);

        return await LandlordListingTransition.ExecuteAsync(
            command,
            (Room room) => room.MarkAvailable(),
            _roomRepository,
            _photoRepository,
            _unitOfWork,
            _storage,
            ct,
            insideTransactionGuard: innerCt => LandlordPublishGuard.EnsureVerifiedPublisherAsync(
                command.LandlordId, _userRepository, _clock.UtcNow, innerCt)).ConfigureAwait(false);
    }
}
