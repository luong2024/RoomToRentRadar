using System.Diagnostics;
using System.Text.Json;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: approveListing</c> (UC-41, BR-LST-06/08, ADR-011): strong <c>If-Match</c>
/// (428/412), landlord eligibility (409, caller is Admin so no 403), atomic approval with the
/// confirmed safety subset, one commit, then resilient audit, first-publication event and notification.
/// </summary>
public sealed class ApproveListingUseCase : IApproveListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IDomainEventPublisher _domainEventPublisher;
    private readonly IPhotoStoragePort _storage;
    private readonly IClock _clock;

    public ApproveListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        IAuditLogRepository auditLogRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        IDomainEventPublisher domainEventPublisher,
        IPhotoStoragePort storage,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRepository);
        ArgumentNullException.ThrowIfNull(pushPort);
        ArgumentNullException.ThrowIfNull(domainEventPublisher);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(clock);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _userRepository = userRepository;
        _unitOfWork = unitOfWork;
        _auditLogRepository = auditLogRepository;
        _notificationRepository = notificationRepository;
        _deviceRepository = deviceRepository;
        _pushPort = pushPort;
        _domainEventPublisher = domainEventPublisher;
        _storage = storage;
        _clock = clock;
    }

    public async Task<MyListingDetailDto> ExecuteAsync(
        ApproveListingCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AdminUserId))
        {
            throw new DomainValidationException("The admin is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.RoomId))
        {
            throw new DomainValidationException("Room id is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null || command.Request.ConfirmedSafetyFeatures is null)
        {
            throw new DomainValidationException(
                "Confirmed safety features are required.", ProblemCodes.ValidationFailed);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);
        var now = _clock.UtcNow;

        var room = await _roomRepository
            .GetByIdAsync(command.RoomId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.RoomNotFound,
                $"Room '{command.RoomId}' was not found.");

        if (room.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current listing version {room.Version}.");
        }

        var landlord = await _userRepository
            .GetByIdAsync(room.LandlordId, ct)
            .ConfigureAwait(false);

        if (landlord is null ||
            landlord.Role != UserRole.Landlord ||
            !landlord.IsVerified ||
            landlord.IsLockedOut(now))
        {
            throw new InvalidStateTransitionException(
                "The listing cannot be approved because its landlord is missing, unverified, not a landlord or locked out.",
                ProblemCodes.InvalidStateTransition);
        }

        var previousStatus = room.Status;
        var previousNeedsReReview = room.NeedsReReview;
        var isFirstPublication = !room.PublishedAtUtc.HasValue;

        room.Approve(command.Request.ConfirmedSafetyFeatures, command.AdminUserId, now);

        await _unitOfWork.ExecuteAsync(
            innerCt => _roomRepository.UpdateAsync(room, innerCt),
            ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            previousStatus = previousStatus.ToString(),
            newStatus = room.Status.ToString(),
            previousNeedsReReview,
            newNeedsReReview = room.NeedsReReview,
            confirmedSafetyFeatures = command.Request.ConfirmedSafetyFeatures
                .Select(feature => feature.ToString())
                .ToArray(),
            isFirstPublication
        });

        await ModerationAuditWriter.WriteAsync(
            _auditLogRepository,
            "LISTING_APPROVED",
            command.AdminUserId,
            room.Id,
            now,
            detailsJson,
            ct).ConfigureAwait(false);

        if (isFirstPublication)
        {
            try
            {
                await _domainEventPublisher
                    .PublishListingPublishedAsync(new ListingPublished(room.Id, room.PublishedAtUtc!.Value), ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning(
                    "Publishing ListingPublished for room '{0}' failed: {1}", room.Id, ex.GetType().Name);
            }
        }

        var (title, body) = NotificationTextLocalizer.FormatListingApproved(
            landlord.PreferredLanguage, room.Title);

        await ModerationNotificationDispatcher.DispatchAsync(
            _notificationRepository,
            _deviceRepository,
            _pushPort,
            room.LandlordId,
            NotificationType.ListingApproved,
            title,
            body,
            room.Id,
            now,
            ct).ConfigureAwait(false);

        var photos = await _photoRepository
            .ListByRoomAsync(room.Id, ct)
            .ConfigureAwait(false);

        return LandlordListingMapper.ToDetail(room, photos, _storage);
    }
}
