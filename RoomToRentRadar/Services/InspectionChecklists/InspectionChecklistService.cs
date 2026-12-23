using System.Text.Json;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.InspectionChecklists;

namespace RoomToRentRadar.Services.InspectionChecklists;

public sealed class InspectionChecklistService(IApiClient api, IAuthenticationSessionService session)
    : IInspectionChecklistService
{
    public static IReadOnlyList<string> ItemCodes { get; } =
        Array.AsReadOnly(new[] { "locks", "lighting", "water_supply", "ventilation" });

    public async Task<InspectionChecklistDto> GetAsync(
        string roomId, (Guid UserId, long Epoch) owner, CancellationToken cancellationToken = default)
    {
        var id = NormalizeRoomId(roomId);
        using var scope = BindSession(owner, cancellationToken);
        var result = await api.GetAsync<InspectionChecklistDto>(Endpoint(id), scope.Token);
        scope.ThrowIfChanged();
        return ValidateResponse(result, id);
    }

    public async Task<InspectionChecklistDto> SaveAsync(
        string roomId, IReadOnlyList<SaveInspectionChecklistItem> items,
        (Guid UserId, long Epoch) owner, CancellationToken cancellationToken = default)
    {
        var id = NormalizeRoomId(roomId);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0 || items.Any(item => item is null || !ItemCodes.Contains(item.Code) ||
            item.Note?.Length > SaveInspectionChecklistItem.MaxNoteLength) || items.Select(item => item.Code).Distinct().Count() != items.Count)
        {
            throw new ArgumentException("Checklist updates must contain unique supported items and valid notes.", nameof(items));
        }

        using var scope = BindSession(owner, cancellationToken);
        var result = await api.PutAsync<SaveInspectionChecklistRequest, InspectionChecklistDto>(
            Endpoint(id), new SaveInspectionChecklistRequest(items), scope.Token);
        scope.ThrowIfChanged();
        return ValidateResponse(result, id);
    }

    private RequestSessionScope BindSession((Guid UserId, long Epoch) owner, CancellationToken cancellationToken)
    {
        var scope = new RequestSessionScope(session, owner.UserId, cancellationToken);
        if (session.SessionEpoch == owner.Epoch) return scope;
        scope.Dispose();
        throw new OperationCanceledException("The checklist owner's authentication session has ended.", cancellationToken);
    }

    private static string NormalizeRoomId(string roomId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        return roomId.Trim();
    }

    private static string Endpoint(string roomId) =>
        $"api/v1/rooms/{Uri.EscapeDataString(roomId)}/inspection-checklist";

    private static InspectionChecklistDto ValidateResponse(InspectionChecklistDto? result, string roomId)
    {
        if (result is null || result.RoomId != roomId || result.Items is null ||
            result.Items.Count != ItemCodes.Count ||
            result.Items.Any(item => item is null || !ItemCodes.Contains(item.Code) || item.Note?.Length > SaveInspectionChecklistItem.MaxNoteLength) ||
            result.Items.Select(item => item.Code).Distinct().Count() != ItemCodes.Count)
        {
            throw new JsonException("The inspection checklist response is incomplete or belongs to another room.");
        }

        return result;
    }
}
