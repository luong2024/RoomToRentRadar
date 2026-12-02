using System.Globalization;
using RoomToRentRadar.Api.Services.SavedSearches;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Notifications;

public interface IVerifiedListingNotificationProcessor
{
    Task<int> ProcessListingAsync(string listingId, CancellationToken cancellationToken = default);
}

/// <summary>
/// US07 / T07.2 — Đối chiếu tin vừa duyệt với các tìm kiếm đã lưu, kiểm tra hạn mức 3 alert/ngày và gửi thông báo đẩy.
/// </summary>
public sealed class VerifiedListingNotificationProcessor(
    ISavedSearchAlertRules alertRules,
    IPushNotificationSender pushSender,
    IPushNotificationStore notificationStore,
    TimeProvider timeProvider,
    ILogger<VerifiedListingNotificationProcessor> logger) : IVerifiedListingNotificationProcessor
{
    public async Task<int> ProcessListingAsync(string listingId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(listingId))
        {
            return 0;
        }

        var candidates = await alertRules.GetAlertCandidatesAsync(listingId.Trim(), cancellationToken);
        if (candidates.Count == 0)
        {
            return 0;
        }

        var sentCount = 0;
        foreach (var candidate in candidates)
        {
            if (!await alertRules.TryRecordAlertAsync(candidate, cancellationToken))
            {
                logger.LogDebug(
                    "Skipped alert for user {UserId}, saved search {SavedSearchId}, listing {ListingId} (rate limit or duplicate).",
                    candidate.UserId,
                    candidate.SavedSearchId,
                    candidate.ListingId);
                continue;
            }

            var message = BuildNotification(candidate, timeProvider.GetUtcNow());
            await pushSender.SendAsync(message, cancellationToken);
            await notificationStore.RecordSentAsync(message, cancellationToken);
            sentCount++;
        }

        return sentCount;
    }

    private static PushNotificationDto BuildNotification(SavedSearchAlertDto candidate, DateTimeOffset sentAt) => new()
    {
        NotificationId = Guid.NewGuid().ToString("N"),
        UserId = candidate.UserId,
        SavedSearchId = candidate.SavedSearchId,
        SavedSearchName = candidate.SavedSearchName,
        ListingId = candidate.ListingId,
        ListingTitle = candidate.ListingTitle,
        Rent = candidate.Rent,
        Title = "Phòng trọ mới phù hợp tìm kiếm đã lưu",
        Body = $"{candidate.ListingTitle} ({candidate.Rent.ToString("N0", CultureInfo.InvariantCulture)} đ/tháng) khớp \"{candidate.SavedSearchName}\".",
        SentAt = sentAt
    };
}
