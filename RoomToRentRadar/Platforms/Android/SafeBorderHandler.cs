using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;

namespace RoomToRentRadar;

internal sealed class SafeBorderHandler : BorderHandler
{
    protected override void DisconnectHandler(ContentViewGroup platformView)
    {
        if (platformView.Handle == IntPtr.Zero)
        {
            return;
        }

        base.DisconnectHandler(platformView);
    }
}
