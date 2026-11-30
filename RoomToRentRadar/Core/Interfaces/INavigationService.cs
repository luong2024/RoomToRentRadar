namespace RoomToRentRadar.Core.Interfaces;

/// <summary>
/// Abstraction for route navigation and flyout presentation so ViewModels do not depend directly on MAUI Shell.
/// </summary>
public interface INavigationService
{
    Task GoToAsync(string route);

    Task GoToAsync(string route, IDictionary<string, object> parameters);

    void OpenFlyout();
}
