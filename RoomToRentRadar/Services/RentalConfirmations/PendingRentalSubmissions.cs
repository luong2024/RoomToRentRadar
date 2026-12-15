using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;

namespace RoomToRentRadar.Services.RentalConfirmations;

public sealed class PendingRentalSubmissions
{
    private readonly IAuthSessionState _session;
    private readonly object _gate = new();
    private readonly Dictionary<(string? RoomId, Guid? RequestId), RentalSubmission> _pending = new();

    public PendingRentalSubmissions(IAuthSessionState session)
    {
        _session = session;
        session.CurrentUserChanged += (_, _) => RemoveExpiredSessions();
    }

    internal RentalSubmission? Find(string? roomId, Guid? requestId)
    {
        lock (_gate)
        {
            var attempt = _pending.GetValueOrDefault((roomId, requestId));
            return attempt is not null && IsCurrent(attempt) ? attempt : null;
        }
    }

    internal void Save(string? roomId, Guid? requestId, RentalSubmission attempt)
    {
        lock (_gate)
        {
            if (IsCurrent(attempt))
                _pending[(roomId, requestId)] = attempt;
        }
    }

    internal void Remove(string? roomId, Guid? requestId, Guid key)
    {
        lock (_gate)
        {
            if (_pending.TryGetValue((roomId, requestId), out var attempt) && attempt.Key == key)
                _pending.Remove((roomId, requestId));
        }
    }

    private bool IsCurrent(RentalSubmission attempt) => _session.IsAuthenticated &&
        attempt.SessionUserId == _session.CurrentUser?.Id && attempt.SessionEpoch == _session.SessionEpoch;

    private void RemoveExpiredSessions()
    {
        lock (_gate)
        {
            foreach (var target in _pending.Where(pair => !IsCurrent(pair.Value)).Select(pair => pair.Key).ToArray())
                _pending.Remove(target);
        }
    }
}
