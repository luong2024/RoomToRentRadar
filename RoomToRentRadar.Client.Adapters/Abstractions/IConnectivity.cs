namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Network reachability monitor used by offline sync components (ADR-004).
/// </summary>
public interface IConnectivity
{
    bool IsOnline { get; }

    event EventHandler? ConnectivityChanged;
}
