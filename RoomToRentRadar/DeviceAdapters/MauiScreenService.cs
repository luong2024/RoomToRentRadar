using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>Keeps the screen awake while turn-by-turn directions are running (BR-DIR-04).</summary>
public sealed class MauiScreenService : IScreenService
{
    public void SetKeepScreenOn(bool keepScreenOn) =>
        MainThread.BeginInvokeOnMainThread(() => DeviceDisplay.Current.KeepScreenOn = keepScreenOn);
}
