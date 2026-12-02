using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Alerts;

/// <summary>
/// Matches a newly published listing against active saved searches, enforcing idempotency (<c>BR-ALR-05</c>),
/// daily push cap (<c>BR-ALR-04</c>), recipient localization (<c>BR-I18N-04</c>), and invalid-token cleanup (<c>BR-ALR-06</c>).
/// </summary>
public sealed class MatchListingAlertsUseCase : IMatchListingAlertsUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly ICampusRepository _campusRepository;
    private readonly IAlertMatchingQueryRepository _queryRepository;
    private readonly IAlertLogRepository _alertLogRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IClock _clock;
    private readonly IReadOnlyList<TimeSpan> _retryDelays;

    public MatchListingAlertsUseCase(
        IRoomRepository roomRepository,
        ICampusRepository campusRepository,
        IAlertMatchingQueryRepository queryRepository,
        IAlertLogRepository alertLogRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        IClock clock,
        PushRetryOptions? retryOptions = null)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(campusRepository);
        ArgumentNullException.ThrowIfNull(queryRepository);
        ArgumentNullException.ThrowIfNull(alertLogRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRepository);
        ArgumentNullException.ThrowIfNull(pushPort);
        ArgumentNullException.ThrowIfNull(clock);

        _roomRepository = roomRepository;
        _campusRepository = campusRepository;
        _queryRepository = queryRepository;
        _alertLogRepository = alertLogRepository;
        _notificationRepository = notificationRepository;
        _deviceRepository = deviceRepository;
        _pushPort = pushPort;
        _clock = clock;
        _retryDelays = (retryOptions ?? PushRetryOptions.Immediate).Delays;
    }

    public async Task<int> ExecuteAsync(string roomId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return 0;
        }

        var room = await _roomRepository.GetByIdAsync(roomId.Trim(), ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available || !room.PublishedAtUtc.HasValue)
        {
            return 0;
        }

        var activeSearches = await _queryRepository.ListActiveSavedSearchesAsync(ct).ConfigureAwait(false);
        if (activeSearches.Count == 0)
        {
            return 0;
        }

        var campuses = (await _campusRepository.GetAllAsync(ct).ConfigureAwait(false))
            .ToDictionary(c => c.Id, StringComparer.Ordinal);

        var matchingSearches = new List<SavedSearch>();
        foreach (var savedSearch in activeSearches)
        {
            if (campuses.TryGetValue(savedSearch.Criteria.CampusId, out var campus) &&
                savedSearch.Criteria.Matches(room, campus))
            {
                matchingSearches.Add(savedSearch);
            }
        }

        if (matchingSearches.Count == 0)
        {
            return 0;
        }

        var recipientIds = matchingSearches.Select(s => s.UserId).Distinct(StringComparer.Ordinal).ToArray();
        var preferences = await _queryRepository.GetRecipientPreferencesAsync(recipientIds, ct).ConfigureAwait(false);
        var devicesByUser = await _deviceRepository.ListByUserIdsAsync(recipientIds, ct).ConfigureAwait(false);

        var now = _clock.UtcNow;
        var localDate = SavedSearch.GetAlertLocalDate(now);
        var alertedCount = 0;

        foreach (var savedSearch in matchingSearches)
        {
            var devices = devicesByUser.TryGetValue(savedSearch.UserId, out var userDevices)
                ? userDevices
                : Array.Empty<DeviceRegistration>();
            var tokens = devices.Select(d => d.PushToken).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal).ToList();

            var canAttemptPush = savedSearch.CanSendPushAlert(pushesSentToday: 0, tokens.Count > 0);
            var reservation = await _alertLogRepository.TryReserveAsync(
                savedSearch.Id,
                room.Id,
                canAttemptPush: canAttemptPush,
                maxDailyPushes: SavedSearch.MaxDailyPushesPerSearch,
                localDate,
                now,
                ct).ConfigureAwait(false);

            if (!reservation.Reserved)
            {
                continue;
            }

            var preferredLanguage = preferences.TryGetValue(savedSearch.UserId, out var pref)
                ? pref.PreferredLanguage
                : User.DefaultPreferredLanguage;
            var (title, body) = NotificationTextLocalizer.FormatNewListingMatch(
                preferredLanguage,
                savedSearch.Name,
                room.Title,
                room.MonthlyRentVnd,
                room.AreaM2);

            var notification = Notification.Create(
                id: Guid.NewGuid().ToString("D"),
                userId: savedSearch.UserId,
                type: NotificationType.NewListingMatch,
                title: title,
                body: body,
                targetType: NotificationTargetType.Room,
                targetId: room.Id,
                utcNow: now);

            await _notificationRepository.AddAsync(notification, ct).ConfigureAwait(false);
            alertedCount++;

            if (reservation.WillPush)
            {
                var pushMessage = new PushMessage(
                    Title: title,
                    Body: body,
                    Type: NotificationType.NewListingMatch,
                    TargetType: NotificationTargetType.Room,
                    TargetId: room.Id);

                var pushed = await SendPushWithRetryAsync(tokens, pushMessage, ct).ConfigureAwait(false);
                if (!pushed)
                {
                    await _alertLogRepository.UpdateWasPushedAsync(savedSearch.Id, room.Id, wasPushed: false, ct).ConfigureAwait(false);
                }
            }
        }

        return alertedCount;
    }

    private async Task<bool> SendPushWithRetryAsync(
        List<string> tokens,
        PushMessage message,
        CancellationToken ct)
    {
        var remainingTokens = new List<string>(tokens);
        var maxAttempts = 1 + _retryDelays.Count;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (remainingTokens.Count == 0)
            {
                return false;
            }

            var result = await _pushPort.SendAsync(remainingTokens, message, ct).ConfigureAwait(false);

            if (result.InvalidTokens.Count > 0)
            {
                await _deviceRepository.DeleteByPushTokensAsync(result.InvalidTokens, ct).ConfigureAwait(false);
                var invalidSet = new HashSet<string>(result.InvalidTokens, StringComparer.Ordinal);
                remainingTokens.RemoveAll(invalidSet.Contains);
            }

            if (result.SuccessCount > 0 || !result.HasTransientFailure)
            {
                return result.SuccessCount > 0;
            }

            if (attempt < _retryDelays.Count)
            {
                var delay = _retryDelays[attempt];
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
            }
        }

        return false;
    }
}
