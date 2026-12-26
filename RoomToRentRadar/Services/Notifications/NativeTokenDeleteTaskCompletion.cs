namespace RoomToRentRadar.Services.Notifications;

internal static class NativeTokenDeleteTaskCompletion
{
    public static void Complete(
        TaskCompletionSource tcs,
        bool isSuccessful,
        bool isCanceled,
        Exception? error = null,
        string? errorMessage = null)
    {
        ArgumentNullException.ThrowIfNull(tcs);

        if (isCanceled)
        {
            tcs.TrySetCanceled();
            return;
        }

        if (isSuccessful)
        {
            tcs.TrySetResult();
            return;
        }

        var message = !string.IsNullOrWhiteSpace(errorMessage)
            ? errorMessage
            : error?.Message ?? "Failed to delete native push registration token.";

        tcs.TrySetException(error is not null
            ? new InvalidOperationException(message, error)
            : new InvalidOperationException(message));
    }
}
