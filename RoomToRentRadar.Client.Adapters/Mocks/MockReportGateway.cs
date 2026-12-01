using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="IReportGateway"/> for Debug builds (US12 / T12.2, BR-RPT-01..03).
/// Enabled only when <see cref="ApiOptions.UseMocks"/> is true in Debug builds (enforced by <see cref="MockGuard"/>).
/// </summary>
public sealed class MockReportGateway : IReportGateway
{
    public const int MaxNoteLength = 500;
    public const int DailyReportLimit = 10;

    private const string DefaultActorId = "mock-user";
    private const string MissingRoomPrefix = "missing-";
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    private readonly ISessionStore? _sessionStore;
    private readonly Func<DateTime> _utcNow;
    private readonly IReadOnlySet<string>? _knownRoomIds;
    private readonly Lock _gate = new();
    private readonly HashSet<(string ActorId, string RoomId)> _openReports = [];
    private readonly Dictionary<(string ActorId, DateOnly LocalDate), int> _dailyCounts = [];

    public MockReportGateway(ISessionStore? sessionStore = null)
        : this(sessionStore, null, null)
    {
    }

    internal MockReportGateway(
        ISessionStore? sessionStore,
        Func<DateTime>? utcNow,
        IReadOnlySet<string>? knownRoomIds = null)
    {
        _sessionStore = sessionStore;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _knownRoomIds = knownRoomIds;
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

        ValidateRequest(request);
        EnsureRoomExists(normalizedRoomId);

        var nowUtc = _utcNow();
        var localDate = DateOnly.FromDateTime(nowUtc.Add(VietnamOffset));

        lock (_gate)
        {
            // BR-RPT-02: one Open report per (user, listing).
            if (_openReports.Contains((actorId, normalizedRoomId)))
            {
                throw new ApiException(
                    "You have already reported this listing.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.AlreadyReported);
            }

            // BR-RPT-02: max 10 reports per user per calendar day (Asia/Ho_Chi_Minh).
            var dailyKey = (actorId, localDate);
            _dailyCounts.TryGetValue(dailyKey, out var countToday);
            if (countToday >= DailyReportLimit)
            {
                throw new ApiException(
                    "Daily report limit exceeded.",
                    HttpStatusCode.TooManyRequests,
                    ProblemCodes.RateLimited);
            }

            _openReports.Add((actorId, normalizedRoomId));
            _dailyCounts[dailyKey] = countToday + 1;
        }

        // BR-RPT-03: report enters the moderation queue with status Open.
        return new ReportCreatedDto(
            Guid.NewGuid().ToString("N"),
            ReportStatus.Open,
            nowUtc);
    }

    private async Task<string> ResolveActorIdAsync(CancellationToken ct)
    {
        if (_sessionStore is null)
        {
            return DefaultActorId;
        }

        // BR-RPT-02 / BR-AUTH-07: reporting requires an authenticated session.
        if (!await _sessionStore.HasValidTokenAsync(ct))
        {
            throw new ApiException(
                "Authentication is required to report a listing.",
                HttpStatusCode.Unauthorized,
                ProblemCodes.Unauthorized);
        }

        var user = await _sessionStore.GetCachedUserProfileAsync(ct);
        return string.IsNullOrWhiteSpace(user?.Id) ? DefaultActorId : user.Id;
    }

    private static void ValidateRequest(CreateReportRequest request)
    {
        // BR-RPT-01 / GUARDRAILS §1.5.1: explicit whitelist validation via Enum.IsDefined.
        if (!Enum.IsDefined(request.Reason))
        {
            throw new ApiException(
                "Invalid report reason.",
                HttpStatusCode.BadRequest,
                ProblemCodes.ValidationFailed,
                new Dictionary<string, string[]> { ["reason"] = ["Report reason is not valid."] });
        }

        var trimmedNote = request.Note?.Trim();

        // BR-RPT-01 / UC-15 E2: note is required when reason is Other.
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
            : roomId.StartsWith(MissingRoomPrefix, StringComparison.OrdinalIgnoreCase);

        if (isMissing)
        {
            throw new ApiException(
                "Listing does not exist.",
                HttpStatusCode.NotFound,
                ProblemCodes.RoomNotFound);
        }
    }
}
