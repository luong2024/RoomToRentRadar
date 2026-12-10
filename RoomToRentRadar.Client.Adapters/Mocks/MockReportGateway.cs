using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="IReportGateway"/> for Debug builds (US12 / T12.2, US18 / T18.1, BR-RPT-01..07).
/// Enabled only when <see cref="ApiOptions.UseMocks"/> is true in Debug builds (enforced by <see cref="MockGuard"/>).
/// </summary>
public sealed class MockReportGateway : IReportGateway
{
    public const int MaxNoteLength = ListingReport.MaxNoteLength;
    public const int DailyReportLimit = ListingReport.MaxDailyReportsPerUser;
    public const int MaxPageSize = 50;

    private const string DefaultActorId = "mock-user";
    private const string MissingPrefix = "missing-";
    private const string AdminPrefix = "admin-";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly ISessionStore? _sessionStore;
    private readonly Func<DateTime> _utcNow;
    private readonly IReadOnlySet<string>? _knownRoomIds;
    private readonly IReadOnlySet<string>? _knownUserIds;
    private readonly IReadOnlySet<string>? _adminUserIds;
    private readonly Lock _gate = new();
    private readonly HashSet<(string ActorId, ReportTargetType TargetType, string TargetId)> _openReports = [];
    private readonly Dictionary<(string ActorId, DateOnly LocalDate), int> _dailyCounts = [];
    private readonly List<(string ActorId, MyReportDto Report)> _submittedReports = [];

    public MockReportGateway(ISessionStore? sessionStore = null)
        : this(sessionStore, null, null, null, null)
    {
    }

    internal MockReportGateway(
        ISessionStore? sessionStore,
        Func<DateTime>? utcNow,
        IReadOnlySet<string>? knownRoomIds = null,
        IReadOnlySet<string>? knownUserIds = null,
        IReadOnlySet<string>? adminUserIds = null)
    {
        _sessionStore = sessionStore;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _knownRoomIds = knownRoomIds;
        _knownUserIds = knownUserIds;
        _adminUserIds = adminUserIds;
    }

    public async Task<ReportCreatedDto> ReportRoomAsync(
        string roomId,
        CreateReportRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(request);

        var actorId = await ResolveActorIdAsync(ct);
        var normalizedRoomId = roomId.Trim();

        ValidateRequest(ReportTargetType.Listing, request);
        EnsureRoomExists(normalizedRoomId);

        return RecordReport(
            actorId,
            ReportTargetType.Listing,
            normalizedRoomId,
            targetSummary: $"Listing {normalizedRoomId}",
            request,
            duplicateMessage: "You have already reported this listing.");
    }

    public async Task<ReportCreatedDto> ReportUserAsync(
        string userId,
        CreateReportRequest request,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(request);

        var actorId = await ResolveActorIdAsync(ct);
        var normalizedUserId = userId.Trim();

        // US18 AC2 / BR-RPT-06: users cannot report themselves.
        if (string.Equals(actorId, normalizedUserId, StringComparison.Ordinal))
        {
            throw new ApiException(
                "Users cannot report themselves.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        ValidateRequest(ReportTargetType.User, request);
        EnsureUserReportable(normalizedUserId);

        return RecordReport(
            actorId,
            ReportTargetType.User,
            normalizedUserId,
            targetSummary: $"User {normalizedUserId}",
            request,
            duplicateMessage: "You have already reported this user.");
    }

    public async Task<PagedResult<MyReportDto>> ListMyReportsAsync(
        ReportStatus? status = null,
        ReportTargetType? targetType = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var actorId = await ResolveActorIdAsync(ct);

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new ApiException(
                "Invalid report status filter.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        if (targetType.HasValue && !Enum.IsDefined(targetType.Value))
        {
            throw new ApiException(
                "Invalid report target type filter.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        if (pageNumber < 1 || pageSize is < 1 or > MaxPageSize)
        {
            throw new ApiException(
                "Invalid paging parameters.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }

        lock (_gate)
        {
            var filtered = _submittedReports
                .Where(entry => string.Equals(entry.ActorId, actorId, StringComparison.Ordinal))
                .Select(entry => entry.Report)
                .Where(report => !status.HasValue || report.Status == status.Value)
                .Where(report => !targetType.HasValue || report.TargetType == targetType.Value)
                .OrderByDescending(report => report.CreatedAtUtc)
                .ThenByDescending(report => report.Id, StringComparer.Ordinal)
                .ToList();

            var offset = (pageNumber - 1) * pageSize;
            var pageItems = filtered.Skip(offset).Take(pageSize).ToList();
            return new PagedResult<MyReportDto>(pageItems, filtered.Count, pageNumber, pageSize);
        }
    }

    private ReportCreatedDto RecordReport(
        string actorId,
        ReportTargetType targetType,
        string targetId,
        string targetSummary,
        CreateReportRequest request,
        string duplicateMessage)
    {
        var nowUtc = _utcNow();
        var localDate = DateOnly.FromDateTime(nowUtc.Add(VietnamOffset));
        var reportId = Guid.NewGuid().ToString("N");
        var trimmedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        lock (_gate)
        {
            // BR-RPT-02: one Open report per (user, target).
            if (_openReports.Contains((actorId, targetType, targetId)))
            {
                throw new ApiException(
                    duplicateMessage,
                    HttpStatusCode.Conflict,
                    ProblemCodes.AlreadyReported);
            }

            // BR-RPT-02: shared max 10 reports per user per calendar day (Asia/Ho_Chi_Minh).
            var dailyKey = (actorId, localDate);
            _dailyCounts.TryGetValue(dailyKey, out var countToday);
            if (countToday >= DailyReportLimit)
            {
                throw new ApiException(
                    "Daily report limit exceeded.",
                    HttpStatusCode.TooManyRequests,
                    ProblemCodes.RateLimited);
            }

            _openReports.Add((actorId, targetType, targetId));
            _dailyCounts[dailyKey] = countToday + 1;
            _submittedReports.Add((
                actorId,
                new MyReportDto(
                    Id: reportId,
                    TargetType: targetType,
                    TargetId: targetId,
                    TargetSummary: targetSummary,
                    Reason: request.Reason,
                    Note: trimmedNote,
                    Status: ReportStatus.Open,
                    CreatedAtUtc: nowUtc,
                    ResolvedAtUtc: null,
                    ResolutionNote: null)));
        }

        // BR-RPT-03: report enters the moderation queue with status Open.
        return new ReportCreatedDto(
            reportId,
            ReportStatus.Open,
            nowUtc);
    }

    private async Task<string> ResolveActorIdAsync(CancellationToken ct)
    {
        if (_sessionStore is null)
        {
            return DefaultActorId;
        }

        // BR-RPT-02 / BR-AUTH-07: reporting and viewing submitted reports require an authenticated session.
        if (!await _sessionStore.HasValidTokenAsync(ct))
        {
            throw new ApiException(
                "Authentication is required to access reports.",
                HttpStatusCode.Unauthorized,
                ProblemCodes.Unauthorized);
        }

        var user = await _sessionStore.GetCachedUserProfileAsync(ct);
        return string.IsNullOrWhiteSpace(user?.Id) ? DefaultActorId : user.Id;
    }

    private static void ValidateRequest(ReportTargetType targetType, CreateReportRequest request)
    {
        // BR-RPT-01 / GUARDRAILS §1.5.1: explicit target-scoped whitelist validation.
        if (!Enum.IsDefined(request.Reason) || !ListingReport.IsReasonAllowedForTarget(targetType, request.Reason))
        {
            throw new ApiException(
                "Invalid report reason.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed,
                new Dictionary<string, string[]> { ["reason"] = ["Report reason is not valid."] });
        }

        var trimmedNote = request.Note?.Trim();

        // BR-RPT-01 / UC-15 E2 / UC-19 E2: note is required when reason is Other.
        if (request.Reason == ReportReason.Other && string.IsNullOrWhiteSpace(trimmedNote))
        {
            throw new ApiException(
                "Note is required when reason is Other.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed,
                new Dictionary<string, string[]> { ["note"] = ["Note is required when reason is Other."] });
        }

        // BR-RPT-01: note max 500 characters.
        if (trimmedNote is not null && trimmedNote.Length > MaxNoteLength)
        {
            throw new ApiException(
                "Note must not exceed 500 characters.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed,
                new Dictionary<string, string[]> { ["note"] = ["Note must be 500 characters or fewer."] });
        }
    }

    private void EnsureRoomExists(string roomId)
    {
        var isMissing = _knownRoomIds is not null
            ? !_knownRoomIds.Contains(roomId)
            : roomId.StartsWith(MissingPrefix, StringComparison.OrdinalIgnoreCase);

        if (isMissing)
        {
            throw new ApiException(
                "Listing does not exist.",
                HttpStatusCode.NotFound,
                ProblemCodes.RoomNotFound);
        }
    }

    private void EnsureUserReportable(string userId)
    {
        var isMissing = _knownUserIds is not null
            ? !_knownUserIds.Contains(userId)
            : userId.StartsWith(MissingPrefix, StringComparison.OrdinalIgnoreCase);

        if (isMissing)
        {
            throw new ApiException(
                "User does not exist.",
                HttpStatusCode.NotFound,
                ProblemCodes.NotFound);
        }

        var isAdmin = _adminUserIds is not null
            ? _adminUserIds.Contains(userId)
            : userId.StartsWith(AdminPrefix, StringComparison.OrdinalIgnoreCase);

        if (isAdmin)
        {
            throw new ApiException(
                "Administrator accounts cannot be reported.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed);
        }
    }
}
