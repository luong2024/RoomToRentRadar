using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadar.Services.Auth.Core;

/// <summary>
/// Transient in-memory holder for Step 1 -> Step 2 Google registration completion.
/// Keeps the Google <c>id_token</c> out of Shell query URIs and persistent storage.
/// </summary>
public sealed record GooglePendingRegistrationContext(
    string IdToken,
    GooglePendingRegistrationDto PendingRegistration,
    string? DeviceInfo);

public interface IGooglePendingRegistrationStore
{
    GooglePendingRegistrationContext? Current { get; }
    void Set(GooglePendingRegistrationContext context);
    void Clear();
}

public sealed class GooglePendingRegistrationStore : IGooglePendingRegistrationStore
{
    private readonly object _lock = new();
    private GooglePendingRegistrationContext? _current;

    public GooglePendingRegistrationContext? Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    public void Set(GooglePendingRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_lock)
        {
            _current = context;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _current = null;
        }
    }
}
