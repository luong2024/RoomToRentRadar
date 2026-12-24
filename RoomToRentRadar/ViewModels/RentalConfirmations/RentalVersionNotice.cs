namespace RoomToRentRadar.ViewModels.RentalConfirmations;

internal static class RentalVersionNotice
{
    public static int? Parse(IDictionary<string, object> query) =>
        query.TryGetValue("notificationVersion", out var value) && int.TryParse(value?.ToString(), out var version) && version > 0
            ? version : null;

    public static string? For(int? notificationVersion, int? currentVersion) =>
        notificationVersion is { } notice && currentVersion is { } current && notice != current
            ? string.Format(RentalScreenViewModel.Text("Rental_NoticeOutdated"), notice, current) : null;
}
