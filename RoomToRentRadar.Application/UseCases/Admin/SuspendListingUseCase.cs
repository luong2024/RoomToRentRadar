using System.Diagnostics;
using System.Text.Json;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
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
/// <c>operationId: suspendListing</c> (UC-41/UC-42, BR-LST-04, ADR-011): strong <c>If-Match</c>
/// (428/412), reason validation enforced by the domain (400), one commit, then resilient audit and a
/// best-effort notification to the landlord. No domain event is raised.
/// </summary>
public sealed class SuspendListingUseCase : ISuspendListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUserRepository _userRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IPhotoStoragePort _storage;
    private readonly IClock _clock;

    public SuspendListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUserRepository userRepository,
        IUnitOfWork unitOfWork,
        IAuditLogRepository auditLogRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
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
        _storage = storage;
        _clock = clock;
    }

    public async Task<MyListingDetailDto> ExecuteAsync(
        SuspendListingCommand command,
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

        if (command.Request is null || command.Request.Reason is null)
        {
            throw new DomainValidationException("The suspension reason is required.", ProblemCodes.ValidationFailed);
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

        var previousStatus = room.Status;
        var previousNeedsReReview = room.NeedsReReview;

        room.Suspend(command.Request.Reason, now);

        await _unitOfWork.ExecuteAsync(
            innerCt => _roomRepository.UpdateAsync(room, innerCt),
            ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            previousStatus = previousStatus.ToString(),
            newStatus = room.Status.ToString(),
            previousNeedsReReview,
            newNeedsReReview = room.NeedsReReview,
            reason = room.StatusReason
        });

        await ModerationAuditWriter.WriteAsync(
            _auditLogRepository,
            "LISTING_SUSPENDED",
            command.AdminUserId,
            room.Id,
            now,
            detailsJson,
            ct).ConfigureAwait(false);

        await NotifyLandlordAsync(room, NotificationType.ListingSuspended, room.StatusReason!, now, ct)
            .ConfigureAwait(false);

        var photos = await _photoRepository
            .ListByRoomAsync(room.Id, ct)
            .ConfigureAwait(false);

        return LandlordListingMapper.ToDetail(room, photos, _storage);
    }

    private async Task NotifyLandlordAsync(
        Domain.Aggregates.Room room,
        NotificationType type,
        string reason,
        DateTime now,
        CancellationToken ct)
    {
        try
        {
            var landlord = await _userRepository
                .GetByIdAsync(room.LandlordId, ct)
                .ConfigureAwait(false);

            if (landlord is null)
            {
                return;
            }

            var (title, body) = NotificationTextLocalizer.FormatListingSuspended(
                landlord.PreferredLanguage, room.Title, reason);

            await ModerationNotificationDispatcher.DispatchAsync(
                _notificationRepository,
                _deviceRepository,
                _pushPort,
                room.LandlordId,
                type,
                title,
                body,
                room.Id,
                now,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Notifying landlord '{0}' about room '{1}' failed: {2}",
                room.LandlordId, room.Id, ex.GetType().Name);
        }
    }
}
