using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Listing moderation report filed by a signed-in user and resolved by an admin
/// (US12, UC-15, UC-42, BR-RPT-01..05, erd.md §4.14).
/// </summary>
public sealed class ListingReport
{
    public const int MaxNoteLength = 500;
    public const int MaxResolutionNoteLength = 500;
    public const int MaxDailyReportsPerUser = 10;
    public const int HighPriorityScamThreshold = 3;

    /// <summary>Vietnam standard time (UTC+7, no DST) used for the daily report quota (BR-RPT-02).</summary>
    public static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public string Id { get; private set; }
    public string RoomId { get; private set; }
    public string ReporterUserId { get; private set; }
    public ReportReason Reason { get; private set; }
    public string? Note { get; private set; }
    public ReportStatus Status { get; private set; }
    public string? ResolvedByUserId { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private ListingReport(
        string id,
        string roomId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        ReportStatus status,
        string? resolvedByUserId,
        string? resolutionNote,
        DateTime createdAtUtc,
        DateTime? resolvedAtUtc,
        int version)
    {
        Id = id;
        RoomId = roomId;
        ReporterUserId = reporterUserId;
        Reason = reason;
        Note = note;
        Status = status;
        ResolvedByUserId = resolvedByUserId;
        ResolutionNote = resolutionNote;
        CreatedAtUtc = createdAtUtc;
        ResolvedAtUtc = resolvedAtUtc;
        Version = version;
    }

    public static ListingReport Create(
        string id,
        string roomId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        DateTime utcNow)
    {
        var normalizedId = RequireNonEmpty(id, "Report id is required.");
        var normalizedRoomId = RequireNonEmpty(roomId, "Room id is required.");
        var normalizedReporterId = RequireNonEmpty(reporterUserId, "Reporter user id is required.");
        ValidateReason(reason);
        var normalizedNote = ValidateReportNote(reason, note);
        var createdAtUtc = EnsureUtc(utcNow);

        return new ListingReport(
            id: normalizedId,
            roomId: normalizedRoomId,
            reporterUserId: normalizedReporterId,
            reason: reason,
            note: normalizedNote,
            status: ReportStatus.Open,
            resolvedByUserId: null,
            resolutionNote: null,
            createdAtUtc: createdAtUtc,
            resolvedAtUtc: null,
            version: 1);
    }

    public static ListingReport Reconstitute(
        string id,
        string roomId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        ReportStatus status,
        string? resolvedByUserId,
        string? resolutionNote,
        DateTime createdAtUtc,
        DateTime? resolvedAtUtc,
        int version)
    {
        var normalizedId = RequireNonEmpty(id, "Report id is required.");
        var normalizedRoomId = RequireNonEmpty(roomId, "Room id is required.");
        var normalizedReporterId = RequireNonEmpty(reporterUserId, "Reporter user id is required.");
        ValidateReason(reason);

        if (!Enum.IsDefined(status))
        {
            throw new DomainValidationException($"Report status '{(int)status}' is not valid.", "VALIDATION_FAILED");
        }

        if (version < 1)
        {
            throw new DomainValidationException("Report version must be at least 1.", "VALIDATION_FAILED");
        }

        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (normalizedNote is not null && normalizedNote.Length > MaxNoteLength)
        {
            throw new DomainValidationException(
                $"Report note must not exceed {MaxNoteLength} characters.",
                "VALIDATION_FAILED");
        }

        var normalizedResolver = string.IsNullOrWhiteSpace(resolvedByUserId) ? null : resolvedByUserId.Trim();
        var normalizedResolutionNote = string.IsNullOrWhiteSpace(resolutionNote) ? null : resolutionNote.Trim();

        return new ListingReport(
            id: normalizedId,
            roomId: normalizedRoomId,
            reporterUserId: normalizedReporterId,
            reason: reason,
            note: normalizedNote,
            status: status,
            resolvedByUserId: normalizedResolver,
            resolutionNote: normalizedResolutionNote,
            createdAtUtc: EnsureUtc(createdAtUtc),
            resolvedAtUtc: resolvedAtUtc.HasValue ? EnsureUtc(resolvedAtUtc.Value) : null,
            version: version);
    }

    /// <summary>
    /// Transitions an <see cref="ReportStatus.Open"/> report to <see cref="ReportStatus.Dismissed"/>
    /// or <see cref="ReportStatus.ActionTaken"/> (BR-RPT-04, UC-42).
    /// </summary>
    public void Resolve(
        string adminUserId,
        ReportResolution resolution,
        string note,
        DateTime utcNow)
    {
        if (Status != ReportStatus.Open)
        {
            throw new InvalidStateTransitionException(
                $"Report '{Id}' is already in terminal state '{Status}' and cannot be resolved again.");
        }

        var normalizedAdminId = RequireNonEmpty(adminUserId, "Admin user id is required.");
        if (!Enum.IsDefined(resolution))
        {
            throw new DomainValidationException(
                $"Report resolution '{(int)resolution}' is not valid.",
                "VALIDATION_FAILED");
        }

        var normalizedNote = ValidateResolutionNote(note);

        Status = resolution == ReportResolution.ActionTaken
            ? ReportStatus.ActionTaken
            : ReportStatus.Dismissed;
        ResolvedByUserId = normalizedAdminId;
        ResolutionNote = normalizedNote;
        ResolvedAtUtc = EnsureUtc(utcNow);
    }

    /// <summary>Called by the repository after an optimistic-concurrency UPDATE succeeds.</summary>
    public void AdvanceVersion()
    {
        Version++;
    }

    /// <summary>
    /// Computes the half-open UTC interval <c>[StartUtc, EndUtc)</c> for the Vietnam (UTC+7) calendar day
    /// containing <paramref name="utcNow"/> (BR-RPT-02).
    /// </summary>
    public static (DateTime StartUtc, DateTime EndUtc) GetVietnamCalendarDayWindowUtc(DateTime utcNow)
    {
        var normalizedUtc = EnsureUtc(utcNow);
        var localDate = normalizedUtc.Add(VietnamUtcOffset).Date;
        var startUtc = DateTime.SpecifyKind(localDate.Subtract(VietnamUtcOffset), DateTimeKind.Utc);
        return (startUtc, startUtc.AddDays(1));
    }

    public static string ValidateResolutionNote(string? note)
    {
        var trimmed = note?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException(
                "Resolution note is required.",
                "VALIDATION_FAILED");
        }

        if (trimmed.Length > MaxResolutionNoteLength)
        {
            throw new DomainValidationException(
                $"Resolution note must not exceed {MaxResolutionNoteLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static void ValidateReason(ReportReason reason)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new DomainValidationException(
                $"Report reason '{(int)reason}' is not a valid reason.",
                "VALIDATION_FAILED");
        }
    }

    private static string? ValidateReportNote(ReportReason reason, string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        // BR-RPT-01 / UC-15 E2: note is required when reason is Other.
        if (reason == ReportReason.Other && trimmed is null)
        {
            throw new DomainValidationException(
                "Note is required when report reason is Other.",
                "VALIDATION_FAILED");
        }

        if (trimmed is not null && trimmed.Length > MaxNoteLength)
        {
            throw new DomainValidationException(
                $"Report note must not exceed {MaxNoteLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static string RequireNonEmpty(string? value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(message, "VALIDATION_FAILED");
        }

        return value.Trim();
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
