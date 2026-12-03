using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Client.Adapters.Caching;

internal sealed class AlwaysOnlineConnectivity : IConnectivity
{
    public bool IsOnline => true;

    public event EventHandler? ConnectivityChanged
    {
        add { }
        remove { }
    }
}
