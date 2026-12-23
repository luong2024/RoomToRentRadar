using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Moderation;

/// <summary>
/// Shared helper that closes all open (Pending / InReview) <see cref="ListingReport"/> aggregates
/// for an admin-removed listing with short retry and ETag concurrency reload handling.
/// </summary>
public static class RemovedListingReportCloser
{
    public const int DefaultMaxAttempts = 3;
    public static readonly Guid SystemReconcilerAdminId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private const string DefaultResolutionNote = "Listing removed by administrator.";
    private const string RemovalResolutionPrefix = "Listing removed: ";

    public static string BuildResolutionNote(string? removalReason)
    {
        if (string.IsNullOrWhiteSpace(removalReason))
        {
            return DefaultResolutionNote;
        }

        var trimmed = removalReason.Trim();
        if (RemovalResolutionPrefix.Length + trimmed.Length <= ListingReport.MaxResolutionNoteLength)
        {
            return $"{RemovalResolutionPrefix}{trimmed}";
        }

        return trimmed.Length <= ListingReport.MaxResolutionNoteLength
            ? trimmed
            : trimmed[..ListingReport.MaxResolutionNoteLength];
    }

    public static async Task<ListingReport> CloseReportAsync(
        IListingReportRepository reportRepository,
        ListingReport report,
        Guid adminId,
        string? removalReason,
        DateTimeOffset reviewedAtUtc,
        int maxAttempts = DefaultMaxAttempts,
        TimeSpan? baseRetryDelay = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentNullException.ThrowIfNull(report);

        var attemptsLimit = Math.Max(1, maxAttempts);
        var retryDelay = baseRetryDelay ?? TimeSpan.FromMilliseconds(50);
        var resolutionNote = BuildResolutionNote(removalReason);

        var (finalReport, _) = await CloseSingleReportCoreAsync(
            reportRepository,
            report,
            adminId,
            resolutionNote,
            reviewedAtUtc,
            attemptsLimit,
            retryDelay,
            cancellationToken);

        return finalReport;
    }

    public static async Task<int> CloseOpenReportsAsync(
        IListingReportRepository reportRepository,
        string roomId,
        Guid adminId,
        string? removalReason,
        DateTimeOffset reviewedAtUtc,
        int maxAttempts = DefaultMaxAttempts,
        TimeSpan? baseRetryDelay = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        var attemptsLimit = Math.Max(1, maxAttempts);
        var retryDelay = baseRetryDelay ?? TimeSpan.FromMilliseconds(50);
        var resolutionNote = BuildResolutionNote(removalReason);
        var openReports = await LoadOpenReportsWithRetryAsync(
            reportRepository,
            roomId.Trim(),
            attemptsLimit,
            retryDelay,
            cancellationToken);

        var resolvedCount = 0;
        foreach (var initialReport in openReports)
        {
            if (initialReport.Status is not (ReportStatus.Pending or ReportStatus.InReview))
            {
                continue;
            }

            var (_, updated) = await CloseSingleReportCoreAsync(
                reportRepository,
                initialReport,
                adminId,
                resolutionNote,
                reviewedAtUtc,
                attemptsLimit,
                retryDelay,
                cancellationToken);
            if (updated)
            {
                resolvedCount++;
            }
        }

        return resolvedCount;
    }

    private static async Task<(ListingReport Report, bool Updated)> CloseSingleReportCoreAsync(
        IListingReportRepository reportRepository,
        ListingReport initialReport,
        Guid adminId,
        string resolutionNote,
        DateTimeOffset reviewedAtUtc,
        int attemptsLimit,
        TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        ListingReport? current = null;
        for (var attempt = 1; attempt <= attemptsLimit; attempt++)
        {
            try
            {
                if (current is null)
                {
                    var latest = await reportRepository.GetByIdAsync(initialReport.Id, initialReport.RoomId, cancellationToken);
                    if (latest is null)
                    {
                        return (initialReport, false);
                    }

                    if (latest.Status is not (ReportStatus.Pending or ReportStatus.InReview))
                    {
                        return (latest, false);
                    }

                    current = latest;
                }

                if (current.Status is ReportStatus.Pending or ReportStatus.InReview)
                {
                    var minimumTimestamp = current.UpdatedAtUtc > current.CreatedAtUtc
                        ? current.UpdatedAtUtc
                        : current.CreatedAtUtc;
                    var effectiveReviewedAtUtc = reviewedAtUtc < minimumTimestamp
                        ? minimumTimestamp
                        : reviewedAtUtc;

                    current.ApplyReviewDecision(
                        ReportStatus.Resolved,
                        adminId,
                        resolutionNote,
                        effectiveReviewedAtUtc);
                }

                await reportRepository.UpdateAsync(current, cancellationToken);
                return (current, true);
            }
            catch (NotFoundException)
            {
                // Report was deleted concurrently; treat as already handled.
                return (current ?? initialReport, false);
            }
            catch (ConcurrencyConflictException)
            {
                var reloaded = await reportRepository.GetByIdAsync(initialReport.Id, initialReport.RoomId, cancellationToken);
                if (reloaded is null)
                {
                    return (current ?? initialReport, false);
                }

                if (reloaded.Status is ReportStatus.Resolved or ReportStatus.Dismissed)
                {
                    return (reloaded, false);
                }

                current = reloaded;
                if (attempt == attemptsLimit)
                {
                    throw;
                }

                if (retryDelay > TimeSpan.Zero)
                {
                    await Task.Delay(retryDelay * attempt, cancellationToken);
                }
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && attempt < attemptsLimit)
            {
                if (retryDelay > TimeSpan.Zero)
                {
                    await Task.Delay(retryDelay * attempt, cancellationToken);
                }
            }
        }

        return (current ?? initialReport, false);
    }

    private static async Task<IReadOnlyList<ListingReport>> LoadOpenReportsWithRetryAsync(
        IListingReportRepository reportRepository,
        string roomId,
        int maxAttempts,
        TimeSpan retryDelay,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await reportRepository.GetOpenReportsByRoomIdAsync(roomId, cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && attempt < maxAttempts)
            {
                if (retryDelay > TimeSpan.Zero)
                {
                    await Task.Delay(retryDelay * attempt, cancellationToken);
                }
            }
        }
    }
}
