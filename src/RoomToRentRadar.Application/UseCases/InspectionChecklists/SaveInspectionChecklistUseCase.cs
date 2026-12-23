using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.InspectionChecklists;

public sealed class SaveInspectionChecklistUseCase : ISaveInspectionChecklistUseCase
{
    private readonly IRoomReader _roomReader;
    private readonly IInspectionChecklistRepository _checklistRepository;
    private readonly TimeProvider _timeProvider;

    public SaveInspectionChecklistUseCase(
        IRoomReader roomReader,
        IInspectionChecklistRepository checklistRepository,
        TimeProvider timeProvider)
    {
        _roomReader = roomReader ?? throw new ArgumentNullException(nameof(roomReader));
        _checklistRepository = checklistRepository ?? throw new ArgumentNullException(nameof(checklistRepository));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<InspectionChecklistDto> ExecuteAsync(
        SaveInspectionChecklistCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        EnsureTenantId(command.TenantId);

        if (command.Items is null)
        {
            throw new RequestValidationException("items", "Checklist items are required.");
        }

        if (command.Items.Any(item => item is null))
        {
            throw new RequestValidationException("items", "Checklist items cannot contain null entries.");
        }

        var room = await GetRoomAsync(command.RoomId, cancellationToken);
        var checklist = await _checklistRepository.GetAsync(
            command.TenantId,
            room.Id,
            cancellationToken)
            ?? InspectionChecklist.CreateDefault(
                command.TenantId,
                room.Id,
                _timeProvider.GetUtcNow());

        var updates = command.Items
            .Select(item => InspectionChecklistItem.Create(
                item.Code,
                item.IsCompleted,
                item.Note))
            .ToList();

        checklist.Apply(updates, _timeProvider.GetUtcNow());
        var saved = await _checklistRepository.SaveAsync(checklist, cancellationToken);
        return saved.ToDto();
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
