using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.InspectionChecklists;

public sealed class GetInspectionChecklistUseCase : IGetInspectionChecklistUseCase
{
    private readonly IRoomReader _roomReader;
    private readonly IInspectionChecklistRepository _checklistRepository;
    private readonly TimeProvider _timeProvider;

    public GetInspectionChecklistUseCase(
        IRoomReader roomReader,
        IInspectionChecklistRepository checklistRepository,
        TimeProvider timeProvider)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _checklistRepository = checklistRepository ?? throw new ArgumentNullException(nameof(checklistRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<InspectionChecklistDto> ExecuteAsync(
        GetInspectionChecklistQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        EnsureTenantId(query.TenantId);

        var room = await GetRoomAsync(query.RoomId, cancellationToken);
        var existing = await _checklistRepository.GetAsync(
            query.TenantId,
            room.Id,
            cancellationToken);

        var checklist = existing ?? InspectionChecklist.CreateDefault(
            query.TenantId,
            room.Id,
            _timeProvider.GetUtcNow());

        return checklist.ToDto();
    }

    private async Task<Room> GetRoomAsync(string roomId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new RequestValidationException("roomId", "Room identifier is required.");
        }

        var normalizedRoomId = roomId.Trim();
        return await _roomReader.GetByIdAsync(normalizedRoomId, cancellationToken)
            ?? throw new NotFoundException($"Room '{normalizedRoomId}' was not found.");
    }

    private static void EnsureTenantId(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("tenantId", "Tenant identifier is required.");
        }
    }
}
