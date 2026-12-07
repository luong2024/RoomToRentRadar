namespace RoomToRentRadar.Services.Device.Core;

/// <summary>
/// Platform and UI dialog abstraction so PageModels never call MAUI static singletons directly (DIP).
/// Implemented by <c>MauiDeviceActions</c>; kept pure C# here for unit testing.
/// </summary>
public interface IDeviceActions
{
    Task ShareTextAsync(string title, string text);

    Task DialPhoneAsync(string phoneNumber);

    Task OpenUriAsync(string uri);

    Task<bool> DisplayAlertAsync(string title, string message, string accept, string cancel);

    Task<string?> DisplayActionSheetAsync(string title, string cancel, params string[] buttons);

    Task DisplayToastAsync(string message);
}
