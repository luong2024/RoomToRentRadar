namespace RoomToRentRadar.Shared.Services;

internal static class ShellDialogService
{
    internal static async Task<bool> DisplayAlertAsync(string title, string message, string accept, string? cancel)
    {
#if ANDROID || IOS || MACCATALYST || WINDOWS
        if (Shell.Current is not null)
        {
            if (cancel is null)
            {
                await Shell.Current.DisplayAlertAsync(title, message, accept);
                return true;
            }

            return await Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
        }
#endif
        return false;
    }
}
