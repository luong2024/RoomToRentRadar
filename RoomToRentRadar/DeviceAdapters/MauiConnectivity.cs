using Microsoft.Maui.ApplicationModel;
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

    // Android raises this on its ConnectivityThread; subscribers (replayer -> coordinator -> page models)
    // mutate bound collections, so hand the event over to the UI thread first (NFR-09).
    private void OnMauiConnectivityChanged(object? sender, MauiNet.ConnectivityChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!_disposed)
            {
                ConnectivityChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }
}
