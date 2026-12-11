using Microsoft.Extensions.Logging;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// <c>operationId: republishListing</c> (UC-33, BR-LST-04, BR-LST-06, BR-ALR-02): Unpublished → Available.
/// The first republish of a migrated legacy room assigns the first-publication timestamps and publishes
/// <c>ListingPublished</c> once after commit; later republishes keep the timestamps and stay silent.
/// </summary>
public sealed class RepublishListingUseCase : IRepublishListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPhotoStoragePort _storage;
    private readonly IDomainEventPublisher _domainEventPublisher;
    private readonly IClock _clock;
    private readonly ILogger<RepublishListingUseCase> _logger;

    public RepublishListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUnitOfWork unitOfWork,
        IPhotoStoragePort storage,
        IUserRepository userRepository,
        IDomainEventPublisher domainEventPublisher,
        IClock clock,
        ILogger<RepublishListingUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(domainEventPublisher);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _unitOfWork = unitOfWork;
        _storage = storage;
        _userRepository = userRepository;
        _domainEventPublisher = domainEventPublisher;
        _clock = clock;
        _logger = logger;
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

        string? firstPublicationRoomId = null;
        DateTime? firstPublicationAtUtc = null;

        var result = await LandlordListingTransition.ExecuteAsync(
            command,
            (Room room) =>
            {
                var isFirstPublication = room.PublishedAtUtc is null;
                room.Republish(_clock.UtcNow);
                if (isFirstPublication)
                {
                    firstPublicationRoomId = room.Id;
                    firstPublicationAtUtc = room.PublishedAtUtc;
                }
            },
            _roomRepository,
            _photoRepository,
            _unitOfWork,
            _storage,
            ct,
            enforceActiveListingCap: true,
            insideTransactionGuard: innerCt => LandlordPublishGuard.EnsureVerifiedPublisherAsync(
                command.LandlordId, _userRepository, _clock.UtcNow, innerCt)).ConfigureAwait(false);

        if (firstPublicationRoomId is not null && firstPublicationAtUtc is { } publishedAtUtc)
        {
            try
            {
                // C11/C12: the row is already committed; an in-process enqueue must not be cancelled by a
                // dropped client connection, otherwise the fast-path alert is silently lost.
                await _domainEventPublisher
                    .PublishListingPublishedAsync(
                        new ListingPublished(firstPublicationRoomId, publishedAtUtc),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to publish ListingPublished event for room {RoomId}; periodic alert sweep will recover.",
                    firstPublicationRoomId);
            }
        }

        return result;
    }
}
