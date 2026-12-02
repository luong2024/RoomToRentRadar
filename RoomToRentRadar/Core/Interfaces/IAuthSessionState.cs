using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Core.Interfaces;

/// <summary>
/// Read-only observable authentication session state for UI views, ViewModels, and route guards.
/// </summary>
public interface IAuthSessionState
{
    /// <summary>
    /// Gets whether there is currently an authenticated user session.
    /// </summary>
    bool IsAuthenticated { get; }

    /// <summary>
    /// Gets whether the initial session restoration attempt has completed.
    /// </summary>
    bool IsInitialized { get; }

    /// <summary>
    /// Gets the current authenticated user's profile, or null if unauthenticated.
    /// </summary>
    AuthUser? CurrentUser { get; }

    /// <summary>
    /// Gets the current session generation identifier, which advances whenever a session is created,
    /// replaced (account switch), or cleared (logout), but remains stable across token rotations
    /// within the same authenticated session.
    /// </summary>
    long SessionEpoch => 0;

    /// <summary>
    /// Event raised when the current authenticated user or authentication status changes.
    /// </summary>
    event EventHandler<AuthUser?>? CurrentUserChanged;

    /// <summary>
    /// Awaits completion of the initial session restoration attempt on application startup.
    /// </summary>
    Task EnsureInitializedAsync(CancellationToken cancellationToken = default);
}
