namespace RoomToRentRadar.Services.Search.Core;

/// <summary>
/// Checks and requests OS notification permission when enabling saved-search alerts (UC-07 A2, ADR-010, BR-ALR-06).
/// </summary>
public interface INotificationPermissionService
{
    Task<bool> IsGrantedAsync();

    Task<bool> RequestAsync();
}
