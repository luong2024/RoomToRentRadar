using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services.Chat.Core;

internal static class ChatBackgroundTask
{
    public static async Task ObserveAsync(Task task, ILogger logger, string operation)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError("Unexpected {ExceptionType} in background chat operation {Operation}.", ex.GetType().Name, operation);
        }
    }
}
