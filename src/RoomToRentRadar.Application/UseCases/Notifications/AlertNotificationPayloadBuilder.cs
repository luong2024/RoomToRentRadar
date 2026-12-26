using System.Globalization;
using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class AlertNotificationPayloadBuilder : IAlertNotificationPayloadBuilder
{
    public PushNotificationMessage BuildNewListingAlert(AlertDispatchCandidateDto candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var formattedPrice = candidate.RoomPrice.ToString("N0", CultureInfo.InvariantCulture);
        var title = $"New room matches \"{candidate.SavedSearchName}\"";
        var body = string.IsNullOrWhiteSpace(candidate.RoomAddress)
            ? $"{candidate.RoomTitle} — {formattedPrice} VND/month"
            : $"{candidate.RoomTitle} — {formattedPrice} VND/month • {candidate.RoomAddress}";

        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["type"] = "saved_search_alert",
            ["alertRecordId"] = candidate.AlertRecordId,
            ["savedSearchId"] = candidate.SavedSearchId.ToString("D"),
            ["savedSearchName"] = candidate.SavedSearchName,
            ["roomId"] = candidate.RoomId,
            ["route"] = $"room-detail?roomId={Uri.EscapeDataString(candidate.RoomId)}"
        };

        return new PushNotificationMessage(
            Title: title,
            Body: body,
            RoomId: candidate.RoomId,
            SavedSearchId: candidate.SavedSearchId,
            Data: data);
    }
}
