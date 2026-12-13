using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// <c>operationId: createListing</c> (UC-30, US08 AC1–AC2, BR-LST-01..04/06/11, BR-AUTH-03, BR-ALR-02/05):
/// verified landlords publish directly. Reloads the caller from the DB (trust gate), enforces the
/// 50-listing cap before and inside the transaction, validates the 3–20 Standard (+0–3 Panorama) photos,
/// builds an <c>Available</c> aggregate with its children and house-rules version 1, inserts the room and
/// attaches the photos in one unit of work, then publishes <c>ListingPublished</c> after the commit as a
/// best-effort alert trigger.
/// </summary>
public sealed class CreateListingUseCase : ICreateListingUseCase
{
    /// <summary>BR-LST-11: at most 50 non-archived listings per landlord.</summary>
    public const int MaxActiveListings = 50;

    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPhotoStoragePort _storage;
    private readonly IAddressCatalogRepository _addressCatalogRepository;
    private readonly IDomainEventPublisher _domainEventPublisher;
    private readonly IClock _clock;
    private readonly ILogger<CreateListingUseCase> _logger;

    public CreateListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUnitOfWork unitOfWork,
        IPhotoStoragePort storage,
        IUserRepository userRepository,
        IDomainEventPublisher domainEventPublisher,
        IClock clock,
        ILogger<CreateListingUseCase> logger,
        IAddressCatalogRepository addressCatalogRepository)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(domainEventPublisher);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(addressCatalogRepository);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _unitOfWork = unitOfWork;
        _storage = storage;
        _userRepository = userRepository;
        _domainEventPublisher = domainEventPublisher;
        _clock = clock;
        _logger = logger;
        _addressCatalogRepository = addressCatalogRepository;
    }

    public async Task<MyListingDetailDto> ExecuteAsync(CreateListingCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.LandlordId))
        {
            throw new DomainValidationException("The landlord is required.");
        }

        var utcNow = _clock.UtcNow;

        // BR-AUTH-03 / C19: a stale JWT must not bypass a recent Admin lock or unverification.
        // Runs before payload validation so a blocked account always gets 403, never a misleading 400.
        await LandlordPublishGuard
            .EnsureVerifiedPublisherAsync(command.LandlordId, _userRepository, utcNow, ct)
            .ConfigureAwait(false);

        var listing = command.Listing
            ?? throw new DomainValidationException("The listing payload is required.");
        ValidateRequiredSections(listing);

        var activeListings = await _roomRepository
            .CountNonArchivedByLandlordAsync(command.LandlordId, ct)
            .ConfigureAwait(false);
        if (activeListings >= MaxActiveListings)
        {
            throw new LimitExceededException(
                $"A landlord can have at most {MaxActiveListings} active listings (BR-LST-11).",
                ProblemCodes.LimitExceeded);
        }

        var photos = await ListingPhotoValidator
            .ValidateAsync(listing.PhotoIds, command.LandlordId, roomId: null, _photoRepository, utcNow, ct)
            .ConfigureAwait(false);

        // Resolve after photo validation so an invalid photo payload never triggers catalog queries (BR-ADDR-03).
        var address = await ListingAddressResolver
            .ResolveAsync(listing.Address, _addressCatalogRepository, ct)
            .ConfigureAwait(false);

        var room = BuildRoom(command.LandlordId, listing, address, utcNow);
        room.SetChildren(
            listing.Amenities,
            listing.SafetyFeatures?.Select(feature => new RoomSafetyFeatureEntry(feature, IsConfirmed: false)),
            BuildHouseRules(room.Id, command.LandlordId, listing.HouseRules, utcNow));

        await _unitOfWork.ExecuteAsync(
            innerCt => AddRoomAndAttachPhotosAsync(command.LandlordId, room, photos.OrderedIds, innerCt),
            ct).ConfigureAwait(false);

        try
        {
            // C11/C12: the row is already committed; an in-process enqueue must not be cancelled by a
            // dropped client connection, otherwise the fast-path alert is silently lost.
            await _domainEventPublisher
                .PublishListingPublishedAsync(
                    new ListingPublished(room.Id, room.PublishedAtUtc!.Value),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // C11/C12: the create is already committed; the 5-minute alert sweep recovers a lost event.
            _logger.LogWarning(
                ex,
                "Failed to publish ListingPublished event for room {RoomId}; periodic alert sweep will recover.",
                room.Id);
        }

        var storedPhotos = await _photoRepository.ListByRoomAsync(room.Id, ct).ConfigureAwait(false);
        return LandlordListingMapper.ToDetail(room, storedPhotos, _storage);
    }

    /// <summary>Body of the unit of work: both writes commit or roll back together (US08 AC2).</summary>
    private async Task AddRoomAndAttachPhotosAsync(
        string landlordId,
        Room room,
        IReadOnlyList<string> photoIds,
        CancellationToken ct)
    {
        // BR-AUTH-03 / M3: re-read the caller inside BEGIN IMMEDIATE so an Admin lock or
        // unverification that lands during photo validation still blocks the commit.
        await LandlordPublishGuard
            .EnsureVerifiedPublisherAsync(landlordId, _userRepository, _clock.UtcNow, ct)
            .ConfigureAwait(false);

        // C09: authoritative cap check under BEGIN IMMEDIATE, serializing 49/50 races.
        var activeListings = await _roomRepository
            .CountNonArchivedByLandlordAsync(landlordId, ct)
            .ConfigureAwait(false);
        if (activeListings >= MaxActiveListings)
        {
            throw new LimitExceededException(
                $"A landlord can have at most {MaxActiveListings} active listings (BR-LST-11).",
                ProblemCodes.LimitExceeded);
        }

        await _roomRepository.AddAsync(room, ct).ConfigureAwait(false);
        await _photoRepository.AttachAsync(landlordId, room.Id, photoIds, ct).ConfigureAwait(false);
    }

    private static void ValidateRequiredSections(UpsertListingRequest listing)
    {
        if (listing.Address is null)
        {
            throw new DomainValidationException("The listing address is required.", ProblemCodes.ValidationFailed);
        }

        if (listing.Location is null)
        {
            throw new DomainValidationException("The listing location is required.", ProblemCodes.ValidationFailed);
        }
    }

    private static Room BuildRoom(
        string landlordId,
        UpsertListingRequest listing,
        ResolvedListingAddress address,
        DateTime utcNow) =>
        Room.Create(
            landlordId: landlordId,
            title: listing.Title,
            roomType: listing.RoomType,
            monthlyRentVnd: listing.MonthlyRentVnd,
            depositVnd: listing.DepositVnd,
            areaM2: listing.AreaM2,
            addressLine: address.AddressLine,
            ward: address.Ward,
            district: address.District,
            latitude: listing.Location.Latitude,
            longitude: listing.Location.Longitude,
            description: listing.Description,
            maxOccupants: listing.MaxOccupants,
            furnishing: listing.Furnishing == default ? null : listing.Furnishing.ToString(),
            availableFrom: listing.AvailableFrom,
            electricityPriceVndPerKwh: listing.Utilities?.ElectricityPriceVndPerKwh,
            waterPriceVnd: listing.Utilities?.WaterPriceVnd,
            waterPriceUnit: listing.Utilities is null || listing.Utilities.WaterPriceUnit == default
                ? null
                : listing.Utilities.WaterPriceUnit.ToString(),
            internetFeeVnd: listing.Utilities?.InternetFeeVnd,
            parkingFeeVnd: listing.Utilities?.ParkingFeeVnd,
            otherFeesNote: listing.Utilities?.OtherFeesNote,
            utcNow: utcNow,
            provinceId: address.ProvinceId,
            provinceName: address.ProvinceName,
            wardId: address.WardId,
            wardName: address.WardName,
            hamletId: address.HamletId,
            hamletName: address.HamletName,
            streetName: address.StreetName);

    private static HouseRuleVersion? BuildHouseRules(
        string roomId,
        string landlordId,
        HouseRulesFields? rules,
        DateTime utcNow) =>
        rules is null
            ? null
            : HouseRuleVersion.Create(
                roomId: roomId,
                versionNumber: 1, // BR-HR-02: create always starts at version 1
                guestPolicy: rules.GuestPolicy,
                cookingPolicy: rules.CookingPolicy,
                parkingAvailable: rules.ParkingAvailable,
                petsAllowed: rules.PetsAllowed,
                smokingAllowed: rules.SmokingAllowed,
                createdByUserId: landlordId,
                utcNow: utcNow,
                quietHoursStart: rules.QuietHoursStart,
                quietHoursEnd: rules.QuietHoursEnd,
                curfewTime: rules.CurfewTime,
                guestPolicyNote: rules.GuestPolicyNote,
                parkingRules: rules.ParkingRules,
                otherRules: rules.OtherRules);
}
