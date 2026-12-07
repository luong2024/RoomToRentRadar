using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.UseCases.Notifications;

/// <summary>
/// Builds a formatted push notification message payload from an alert dispatch candidate (SRP).
/// </summary>
public interface IAlertNotificationPayloadBuilder
{
    PushNotificationMessage BuildNewListingAlert(AlertDispatchCandidateDto candidate);
}
