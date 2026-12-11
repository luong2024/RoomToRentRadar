using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary><c>operationId: republishListing</c> (UC-33, BR-LST-04): Unpublished → Available.</summary>
public sealed class RepublishListingUseCase : IRepublishListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPhotoStoragePort _storage;
    private readonly IClock _clock;

    public RepublishListingUseCase(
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

        if (string.IsNullOrWhiteSpace(command.LandlordId))
        {
            throw new DomainValidationException("The landlord is required.");
        }

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new DomainValidationException("Room id is required.");
        }

        // BR-AUTH-03 / C19: republishing re-activates a listing, so re-check the account in the DB.
        await LandlordPublishGuard
            .EnsureVerifiedPublisherAsync(command.LandlordId, _userRepository, _clock.UtcNow, ct)
            .ConfigureAwait(false);

        return await LandlordListingTransition.ExecuteAsync(
            command,
            (Room room) => room.Republish(),
            _roomRepository,
            _photoRepository,
            _unitOfWork,
            _storage,
            ct,
            enforceActiveListingCap: true,
            insideTransactionGuard: innerCt => LandlordPublishGuard.EnsureVerifiedPublisherAsync(
                command.LandlordId, _userRepository, _clock.UtcNow, innerCt)).ConfigureAwait(false);
    }
}
