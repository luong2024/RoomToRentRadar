using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Session;

namespace RoomToRentRadar.DeviceAdapters;

public sealed class MauiThemeApplier : IThemeApplier
{
    public void Apply(string themeCode)
    {
        var target = themeCode switch
        {
            ThemeCodes.Light => AppTheme.Light,
            ThemeCodes.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };

        void SetTheme()
        {
            if (Application.Current is not null)
            {
                Application.Current.UserAppTheme = target;
            }
        }

        if (MainThread.IsMainThread)
        {
            SetTheme();
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(SetTheme);
        }
    }
}
