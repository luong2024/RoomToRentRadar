namespace RoomToRentRadar.Core.Interfaces;

/// <summary>
/// Coordinates back and Shell navigation blocking while a form submission or modal picker is active.
/// </summary>
public interface ISubmissionNavigationGuard
{
    bool ShouldBlockNavigation(bool isForcedSessionRedirect = false);

    bool ShouldBlockNavigation(string? targetRoute) => ShouldBlockNavigation();
}
