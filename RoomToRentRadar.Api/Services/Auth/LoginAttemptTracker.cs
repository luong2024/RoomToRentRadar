namespace RoomToRentRadar.Api.Services.Auth;

/// <summary>Theo dõi số lần đăng nhập sai theo email để chống dò mật khẩu (US17 T17.1).</summary>
public interface ILoginAttemptTracker
{
    /// <summary>Thời gian còn bị khoá; null nếu được phép thử đăng nhập.</summary>
    TimeSpan? GetRemainingLockout(string normalizedEmail);

    void RecordFailure(string normalizedEmail);

    void Reset(string normalizedEmail);
}

/// <summary>
/// Khoá 15 phút sau 5 lần sai liên tiếp trong 15 phút. Lưu in-memory (một instance API);
/// khi scale nhiều instance cần chuyển sang kho dùng chung.
/// </summary>
public sealed class InMemoryLoginAttemptTracker(TimeProvider? timeProvider = null) : ILoginAttemptTracker
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, AttemptState> _states = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public TimeSpan? GetRemainingLockout(string normalizedEmail)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_states.TryGetValue(normalizedEmail, out var state) || state.LockedUntil is not { } until)
            {
                return null;
            }

            if (until > now)
            {
                return until - now;
            }

            _states.Remove(normalizedEmail);
            return null;
        }
    }

    public void RecordFailure(string normalizedEmail)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_states.TryGetValue(normalizedEmail, out var state) || now - state.WindowStart > LockoutDuration)
            {
                state = new AttemptState { WindowStart = now };
                _states[normalizedEmail] = state;
            }

            state.Failures++;
            if (state.Failures >= MaxFailedAttempts)
            {
                state.LockedUntil = now + LockoutDuration;
            }
        }
    }

    public void Reset(string normalizedEmail)
    {
        lock (_gate)
        {
            _states.Remove(normalizedEmail);
        }
    }

    private sealed class AttemptState
    {
        public DateTimeOffset WindowStart { get; init; }
        public int Failures { get; set; }
        public DateTimeOffset? LockedUntil { get; set; }
    }
}
