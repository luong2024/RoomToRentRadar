using System.Text.Json;
using RoomToRentRadar.Application.Mappers;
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
/// <c>operationId: acknowledgeListingChanges</c> (UC-41 A1, BR-LST-05, ADR-011): strong
/// <c>If-Match</c> (428/412), then clear <c>NeedsReReview</c> only on a live listing. No notification
/// and no domain event; the audit entry records the before/after state.
/// </summary>
public sealed class AcknowledgeListingChangesUseCase : IAcknowledgeListingChangesUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IPhotoStoragePort _storage;
    private readonly IClock _clock;

    public AcknowledgeListingChangesUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUnitOfWork unitOfWork,
        IAuditLogRepository auditLogRepository,
        IPhotoStoragePort storage,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(clock);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _unitOfWork = unitOfWork;
        _auditLogRepository = auditLogRepository;
        _storage = storage;
        _clock = clock;
    }

    public async Task<MyListingDetailDto> ExecuteAsync(
        AcknowledgeListingChangesCommand command,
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

        room.AcknowledgeChanges(now);

        await _unitOfWork.ExecuteAsync(
            innerCt => _roomRepository.UpdateAsync(room, innerCt),
            ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            previousStatus = previousStatus.ToString(),
            newStatus = room.Status.ToString(),
            previousNeedsReReview,
            newNeedsReReview = room.NeedsReReview
        });

        await ModerationAuditWriter.WriteAsync(
            _auditLogRepository,
            "LISTING_CHANGES_ACKNOWLEDGED",
            command.AdminUserId,
            room.Id,
            now,
            detailsJson,
            ct).ConfigureAwait(false);

        var photos = await _photoRepository
            .ListByRoomAsync(room.Id, ct)
            .ConfigureAwait(false);

        return LandlordListingMapper.ToDetail(room, photos, _storage);
    }
}
