namespace RoomToRentRadar.Core.Interfaces;

/// <summary>
/// Abstraction for route-based navigation so ViewModels do not depend directly on MAUI Shell.
/// </summary>
public interface INavigationService
{
    Task GoToAsync(string route);
}
