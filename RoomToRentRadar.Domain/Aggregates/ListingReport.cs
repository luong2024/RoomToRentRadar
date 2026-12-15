using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Moderation report targeting either a listing or a user, filed by a signed-in user and resolved by
/// an admin (US12, US18, UC-15, UC-19, UC-26, UC-42, BR-RPT-01..08, erd.md §4.14).
/// </summary>
public sealed class ListingReport
{
    public const int MaxNoteLength = 500;
    public const int MaxResolutionNoteLength = 500;
    public const int MaxDailyReportsPerUser = 10;
    public const int HighPriorityScamThreshold = 3;

    /// <summary>Vietnam standard time (UTC+7, no DST) used for the daily report quota (BR-RPT-02).</summary>
    public static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    /// <summary>Whitelist of allowed reasons for Listing reports (BR-RPT-01).</summary>
    public static readonly IReadOnlySet<ReportReason> ListingReasons = new HashSet<ReportReason>
    {
        ReportReason.Scam,
        ReportReason.IncorrectInformation,
        ReportReason.AlreadyRented,
        ReportReason.Duplicate,
        ReportReason.InappropriateContent,
        ReportReason.Other
    };

    /// <summary>Whitelist of allowed reasons for User reports (US18 AC1, BR-RPT-01).</summary>
    public static readonly IReadOnlySet<ReportReason> UserReasons = new HashSet<ReportReason>
    {
        ReportReason.Scam,
        ReportReason.Harassment,
        ReportReason.Spam,
        ReportReason.FakeProfile,
        ReportReason.InappropriateContent,
        ReportReason.Other
    };

    public string Id { get; private set; }
    public ReportTargetType TargetType { get; private set; }
    public string? RoomId { get; private set; }
    public string? TargetUserId { get; private set; }
    public string ReporterUserId { get; private set; }
    public ReportReason Reason { get; private set; }
    public string? Note { get; private set; }
    public ReportStatus Status { get; private set; }
    public string? ResolvedByUserId { get; private set; }
    public ReportEnforcementAction? EnforcementAction { get; private set; }
    public string? ResolutionNote { get; private set; }
    public string? ConversationId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string TargetId => TargetType == ReportTargetType.Listing
        ? RoomId!
        : TargetUserId!;

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private ListingReport(
        string id,
        ReportTargetType targetType,
        string? roomId,
        string? targetUserId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        ReportStatus status,
        string? resolvedByUserId,
        ReportEnforcementAction? enforcementAction,
        string? resolutionNote,
        string? conversationId,
        DateTime createdAtUtc,
        DateTime? resolvedAtUtc,
        int version)
    {
        Id = id;
        TargetType = targetType;
        RoomId = roomId;
        TargetUserId = targetUserId;
        ReporterUserId = reporterUserId;
        Reason = reason;
        Note = note;
        Status = status;
        ResolvedByUserId = resolvedByUserId;
        EnforcementAction = enforcementAction;
        ResolutionNote = resolutionNote;
        ConversationId = conversationId;
        CreatedAtUtc = createdAtUtc;
        ResolvedAtUtc = resolvedAtUtc;
        Version = version;
    }

    /// <summary>Creates a listing report (US12 / BR-RPT-01..03). Equivalent to <see cref="CreateForListing"/>.</summary>
    public static ListingReport Create(
        string id,
        string roomId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        DateTime utcNow) =>
        CreateForListing(id, roomId, reporterUserId, reason, note, utcNow);

    /// <summary>Creates a new Open report targeting a listing (US12, BR-RPT-01..03).</summary>
    public static ListingReport CreateForListing(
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
        ValidateReasonForTarget(ReportTargetType.Listing, reason);
        var normalizedNote = ValidateReportNote(reason, note);
        var createdAtUtc = EnsureUtc(utcNow);

        return new ListingReport(
            id: normalizedId,
            targetType: ReportTargetType.Listing,
            roomId: normalizedRoomId,
            targetUserId: null,
            reporterUserId: normalizedReporterId,
            reason: reason,
            note: normalizedNote,
            status: ReportStatus.Open,
            resolvedByUserId: null,
            enforcementAction: null,
            resolutionNote: null,
            conversationId: null,
            createdAtUtc: createdAtUtc,
            resolvedAtUtc: null,
            version: 1);
    }

    public static ListingReport CreateForUser(
        string id,
        string targetUserId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        DateTime utcNow,
        string? conversationId = null)
    {
        var normalizedId = RequireNonEmpty(id, "Report id is required.");
        var normalizedTargetUserId = RequireNonEmpty(targetUserId, "Target user id is required.");
        var normalizedReporterId = RequireNonEmpty(reporterUserId, "Reporter user id is required.");

        if (string.Equals(normalizedTargetUserId, normalizedReporterId, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "Users cannot report themselves.",
                "VALIDATION_FAILED");
        }

        ValidateReasonForTarget(ReportTargetType.User, reason);
        var normalizedNote = ValidateReportNote(reason, note);
        var normalizedConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim();
        var createdAtUtc = EnsureUtc(utcNow);

        return new ListingReport(
            id: normalizedId,
            targetType: ReportTargetType.User,
            roomId: null,
            targetUserId: normalizedTargetUserId,
            reporterUserId: normalizedReporterId,
            reason: reason,
            note: normalizedNote,
            status: ReportStatus.Open,
            resolvedByUserId: null,
            enforcementAction: null,
            resolutionNote: null,
            conversationId: normalizedConversationId,
            createdAtUtc: createdAtUtc,
            resolvedAtUtc: null,
            version: 1);
    }

    public static ListingReport Reconstitute(
        string id,
        string? roomId,
        string reporterUserId,
        ReportReason reason,
        string? note,
        ReportStatus status,
        string? resolvedByUserId,
        string? resolutionNote,
        DateTime createdAtUtc,
        DateTime? resolvedAtUtc,
        int version,
        ReportTargetType targetType = ReportTargetType.Listing,
        string? targetUserId = null,
        ReportEnforcementAction? enforcementAction = null,
        string? conversationId = null)
    {
        var normalizedId = RequireNonEmpty(id, "Report id is required.");
        var normalizedReporterId = RequireNonEmpty(reporterUserId, "Reporter user id is required.");

        if (!Enum.IsDefined(targetType))
        {
            throw new DomainValidationException(
                $"Report target type '{(int)targetType}' is not valid.",
                "VALIDATION_FAILED");
        }

        var trimmedRoomId = string.IsNullOrWhiteSpace(roomId) ? null : roomId.Trim();
        var trimmedTargetUserId = string.IsNullOrWhiteSpace(targetUserId) ? null : targetUserId.Trim();
        var trimmedConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim();

        if (targetType == ReportTargetType.Listing)
        {
            if (trimmedRoomId is null)
            {
                throw new DomainValidationException("Room id is required for listing reports.", "VALIDATION_FAILED");
            }

            if (trimmedTargetUserId is not null)
            {
                throw new DomainValidationException("Listing reports cannot specify a target user id.", "VALIDATION_FAILED");
            }

            if (trimmedConversationId is not null)
            {
                throw new DomainValidationException("Listing reports cannot specify a conversation id.", "VALIDATION_FAILED");
            }
        }
        else
        {
            if (trimmedTargetUserId is null)
            {
                throw new DomainValidationException("Target user id is required for user reports.", "VALIDATION_FAILED");
            }

            if (trimmedRoomId is not null)
            {
                throw new DomainValidationException("User reports cannot specify a room id.", "VALIDATION_FAILED");
            }

            if (string.Equals(trimmedTargetUserId, normalizedReporterId, StringComparison.Ordinal))
            {
                throw new DomainValidationException("Users cannot report themselves.", "VALIDATION_FAILED");
            }
        }

        ValidateReasonForTarget(targetType, reason);

        if (!Enum.IsDefined(status))
        {
            throw new DomainValidationException($"Report status '{(int)status}' is not valid.", "VALIDATION_FAILED");
        }

        if (enforcementAction.HasValue)
        {
            if (!Enum.IsDefined(enforcementAction.Value))
            {
                throw new DomainValidationException(
                    $"Enforcement action '{(int)enforcementAction.Value}' is not valid.",
                    "VALIDATION_FAILED");
            }

            if (status != ReportStatus.ActionTaken)
            {
                throw new DomainValidationException(
                    "Enforcement action is only valid when report status is ActionTaken.",
                    "VALIDATION_FAILED");
            }

            if (!IsEnforcementActionAllowedForTarget(targetType, enforcementAction.Value))
            {
                throw new DomainValidationException(
                    $"Enforcement action '{enforcementAction.Value}' is not valid for target type '{targetType}'.",
                    "VALIDATION_FAILED");
            }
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
        var normalizedResolutionNote = ValidateOptionalResolutionNote(resolutionNote);

        return new ListingReport(
            id: normalizedId,
            targetType: targetType,
            roomId: trimmedRoomId,
            targetUserId: trimmedTargetUserId,
            reporterUserId: normalizedReporterId,
            reason: reason,
            note: normalizedNote,
            status: status,
            resolvedByUserId: normalizedResolver,
            enforcementAction: enforcementAction,
            resolutionNote: normalizedResolutionNote,
            conversationId: trimmedConversationId,
            createdAtUtc: EnsureUtc(createdAtUtc),
            resolvedAtUtc: resolvedAtUtc.HasValue ? EnsureUtc(resolvedAtUtc.Value) : null,
            version: version);
    }

    public static bool IsReasonAllowedForTarget(ReportTargetType targetType, ReportReason reason) =>
        targetType switch
        {
            ReportTargetType.Listing => ListingReasons.Contains(reason),
            ReportTargetType.User => UserReasons.Contains(reason),
            _ => false
        };

    public static bool IsEnforcementActionAllowedForTarget(
        ReportTargetType targetType,
        ReportEnforcementAction action) =>
        (targetType, action) switch
        {
            (ReportTargetType.Listing, ReportEnforcementAction.SuspendListing) => true,
            (ReportTargetType.Listing, ReportEnforcementAction.WarnUser) => true,
            (ReportTargetType.User, ReportEnforcementAction.WarnUser) => true,
            (ReportTargetType.User, ReportEnforcementAction.LockUser) => true,
            _ => false
        };

    public void Resolve(
        string adminUserId,
        ReportResolution resolution,
        ReportEnforcementAction? action,
        string? note,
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

        if (resolution == ReportResolution.Dismissed)
        {
            if (action.HasValue)
            {
                throw new DomainValidationException(
                    "Enforcement action cannot be specified when dismissing a report.",
                    "VALIDATION_FAILED");
            }

            Status = ReportStatus.Dismissed;
            EnforcementAction = null;
            ResolutionNote = ValidateOptionalResolutionNote(note);
        }
        else
        {
            if (!action.HasValue)
            {
                throw new DomainValidationException(
                    "Enforcement action is required when taking action on a report.",
                    "VALIDATION_FAILED");
            }

            if (!Enum.IsDefined(action.Value))
            {
                throw new DomainValidationException(
                    $"Enforcement action '{(int)action.Value}' is not valid.",
                    "VALIDATION_FAILED");
            }

            if (!IsEnforcementActionAllowedForTarget(TargetType, action.Value))
            {
                throw new DomainValidationException(
                    $"Enforcement action '{action.Value}' is not valid for target type '{TargetType}'.",
                    "VALIDATION_FAILED");
            }

            Status = ReportStatus.ActionTaken;
            EnforcementAction = action.Value;
            ResolutionNote = ValidateResolutionNote(note);
        }

        ResolvedByUserId = normalizedAdminId;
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

    public static string? ValidateOptionalResolutionNote(string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmed is not null && trimmed.Length > MaxResolutionNoteLength)
        {
            throw new DomainValidationException(
                $"Resolution note must not exceed {MaxResolutionNoteLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static void ValidateReasonForTarget(ReportTargetType targetType, ReportReason reason)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new DomainValidationException(
                $"Report reason '{(int)reason}' is not a valid reason.",
                "VALIDATION_FAILED");
        }

        if (!IsReasonAllowedForTarget(targetType, reason))
        {
            throw new DomainValidationException(
                $"Report reason '{reason}' is not valid for target type '{targetType}'.",
                "VALIDATION_FAILED");
        }
    }

    private static string? ValidateReportNote(ReportReason reason, string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        // BR-RPT-01 / UC-15 E2 / UC-19 E2: note is required when reason is Other.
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
