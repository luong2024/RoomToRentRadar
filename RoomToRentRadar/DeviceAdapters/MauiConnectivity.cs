using MauiNet = Microsoft.Maui.Networking;
using IAppConnectivity = RoomToRentRadar.Client.Adapters.Abstractions.IConnectivity;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Wraps <see cref="MauiNet.Connectivity.Current"/> behind <see cref="IAppConnectivity"/> (ADR-004).
/// </summary>
public sealed class MauiConnectivity : IAppConnectivity, IDisposable
{
    private volatile bool _disposed;

    public MauiConnectivity()
    {
        MauiNet.Connectivity.Current.ConnectivityChanged += OnMauiConnectivityChanged;
    }

    public bool IsOnline =>
        MauiNet.Connectivity.Current.NetworkAccess == MauiNet.NetworkAccess.Internet;

    public event EventHandler? ConnectivityChanged;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MauiNet.Connectivity.Current.ConnectivityChanged -= OnMauiConnectivityChanged;
    }

    private void OnMauiConnectivityChanged(object? sender, MauiNet.ConnectivityChangedEventArgs e)
    {
        if (!_disposed)
        {
            ConnectivityChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
