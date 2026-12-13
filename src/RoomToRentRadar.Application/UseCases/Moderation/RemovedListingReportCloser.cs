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

            var current = initialReport;
            for (var attempt = 1; attempt <= attemptsLimit; attempt++)
            {
                try
                {
                    if (current.Status is ReportStatus.Pending or ReportStatus.InReview)
                    {
                        current.ApplyReviewDecision(
                            ReportStatus.Resolved,
                            adminId,
                            resolutionNote,
                            reviewedAtUtc);
                    }

                    await reportRepository.UpdateAsync(current, cancellationToken);
                    resolvedCount++;
                    break;
                }
                catch (NotFoundException)
                {
                    // Report was deleted concurrently; treat as already handled.
                    break;
                }
                catch (ConcurrencyConflictException)
                {
                    var reloaded = await reportRepository.GetByIdAsync(current.Id, current.RoomId, cancellationToken);
                    if (reloaded is null || reloaded.Status is ReportStatus.Resolved or ReportStatus.Dismissed)
                    {
                        break;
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
        }

        return resolvedCount;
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
