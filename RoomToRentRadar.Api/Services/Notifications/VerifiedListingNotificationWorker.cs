namespace RoomToRentRadar.Api.Services.Notifications;

/// <summary>
/// US07 / T07.2 — BackgroundService lắng nghe sự kiện tin đăng được duyệt để gửi push alert.
/// </summary>
public sealed class VerifiedListingNotificationWorker(
    IVerifiedListingAlertQueue alertQueue,
    IServiceScopeFactory scopeFactory,
    ILogger<VerifiedListingNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            string listingId;
            try
            {
                listingId = await alertQueue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<IVerifiedListingNotificationProcessor>();
                var sent = await processor.ProcessListingAsync(listingId, stoppingToken);

                logger.LogInformation(
                    "Processed verified listing {ListingId}: dispatched {Count} push notifications.",
                    listingId,
                    sent);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error dispatching push notifications for verified listing {ListingId}.", listingId);
            }
        }
    }
}
