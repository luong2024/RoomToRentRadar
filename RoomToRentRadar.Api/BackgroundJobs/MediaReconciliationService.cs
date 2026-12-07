using System.Globalization;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;

namespace RoomToRentRadar.Api.BackgroundJobs;

/// <summary>
/// Hourly disk ↔ DB reconciliation (BR-MED-03, ADR-008; system-architecture §6.4): deletes unreferenced
/// <c>rooms/...</c> files older than the grace period and logs referenced keys whose file is missing.
/// Runs after the first interval — never at startup. Gate: <c>Media:Reconciliation:Enabled</c>;
/// cadence: <c>Media:Reconciliation:IntervalMinutes</c> (default 60). A failed tick retries next tick.
/// </summary>
public sealed class MediaReconciliationService : BackgroundService
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Largest period <see cref="PeriodicTimer"/> accepts (uint.MaxValue - 1 ms, ~49.7 days). Guarding
    /// against this also prevents <see cref="TimeSpan.FromMinutes(double)"/> from overflowing on huge
    /// finite values such as <c>1e300</c>.
    /// </summary>
    private static readonly TimeSpan MaxInterval = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MediaReconciliationService> _logger;

    public MediaReconciliationService(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<MediaReconciliationService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);

        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Reads <c>Media:Reconciliation:IntervalMinutes</c> as a double. A missing, non-numeric, non-finite,
    /// non-positive or out-of-range value falls back to 60 minutes so a bad setting can never disable,
    /// hot-loop or fault the job. Out of range means above the <see cref="PeriodicTimer"/> maximum (which
    /// also prevents <see cref="TimeSpan.FromMinutes(double)"/> overflow on values such as <c>1e300</c>)
    /// or a value that rounds down to <see cref="TimeSpan.Zero"/>.
    /// </summary>
    public static TimeSpan ResolveInterval(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var raw = configuration["Media:Reconciliation:IntervalMinutes"];
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) ||
            !double.IsFinite(minutes) ||
            minutes <= 0 ||
            minutes > MaxInterval.TotalMinutes)
        {
            return DefaultInterval;
        }

        var interval = TimeSpan.FromMinutes(minutes);
        return interval > TimeSpan.Zero ? interval : DefaultInterval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("Media:Reconciliation:Enabled", defaultValue: true))
        {
            _logger.LogInformation(
                "Media reconciliation is disabled by configuration (Media:Reconciliation:Enabled=false).");
            return;
        }

        using var timer = new PeriodicTimer(ResolveInterval(_configuration));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var useCase = scope.ServiceProvider.GetRequiredService<IReconcileMediaStorageUseCase>();
                var result = await useCase.ExecuteAsync(stoppingToken);

                // Counts only: never log absolute paths, bytes or secrets.
                _logger.LogInformation(
                    "Media reconciliation finished: scanned {ScannedFiles}, referenced {ReferencedKeys}, " +
                    "orphan candidates {OrphanCandidates}, deleted {DeletedFiles}, " +
                    "delete failures {DeleteFailures}, missing files {MissingFiles}.",
                    result.ScannedFiles,
                    result.ReferencedKeys,
                    result.OrphanCandidates,
                    result.DeletedFiles,
                    result.DeleteFailures,
                    result.MissingFiles);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // A failed sweep must not kill the background loop; the next tick retries.
                // Log the type only: exception messages can carry absolute filesystem paths (§7.2).
                _logger.LogError("Media reconciliation sweep failed: {ExceptionType}", exception.GetType().Name);
            }
        }
    }
}
