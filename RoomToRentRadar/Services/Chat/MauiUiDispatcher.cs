using RoomToRentRadar.Services.Chat.Core;

namespace RoomToRentRadar.Services.Chat;

/// <summary>Posts chat callbacks to the MAUI main thread (US14).</summary>
public sealed class MauiUiDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (MainThread.IsMainThread)
        {
            action();
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(action);
        }
    }
}
