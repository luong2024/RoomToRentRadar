using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RentalConfirmations;

namespace RoomToRentRadar.Services.RentalConfirmations;

public sealed class PendingRentalSubmissions
{
    private readonly IAuthSessionState _session;
    private readonly object _gate = new();
    private readonly Dictionary<(string? RoomId, Guid? RequestId), RentalSubmission> _pending = new();
    private readonly Dictionary<(string? RoomId, Guid? RequestId), (Guid? UserId, long Epoch, RentalConfirmation Result)> _resolved = new();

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

    internal RentalConfirmation? TakeResult(string? roomId, Guid? requestId)
    {
        lock (_gate)
        {
            if (_resolved.Remove((roomId, requestId), out var result) && _session.IsAuthenticated &&
                result.UserId == _session.CurrentUser?.Id && result.Epoch == _session.SessionEpoch)
                return result.Result;
            return null;
        }
    }

    internal async Task ReconcileAsync(IRentalConfirmationService service, CancellationToken cancellationToken)
    {
        KeyValuePair<(string? RoomId, Guid? RequestId), RentalSubmission>[] attempts;
        lock (_gate)
            attempts = _pending.Where(pair => IsCurrent(pair.Value)).ToArray();

        foreach (var (target, attempt) in attempts)
        {
            RentalConfirmation? result;
            try
            {
                result = await service.FindSubmissionResultAsync(attempt, cancellationToken);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or System.Text.Json.JsonException
                or OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                continue;
            }
            if (result is null)
                continue;

            lock (_gate)
            {
                if (IsCurrent(attempt) && _pending.TryGetValue(target, out var current) && current.Key == attempt.Key)
                {
                    _pending.Remove(target);
                    _resolved[target] = (attempt.SessionUserId, attempt.SessionEpoch, result);
                }
            }
        }
    }

    private bool IsCurrent(RentalSubmission attempt) => _session.IsAuthenticated &&
        attempt.SessionUserId == _session.CurrentUser?.Id && attempt.SessionEpoch == _session.SessionEpoch;

    private void RemoveExpiredSessions()
    {
        lock (_gate)
        {
            _resolved.Clear();
            foreach (var target in _pending.Where(pair => !IsCurrent(pair.Value)).Select(pair => pair.Key).ToArray())
                _pending.Remove(target);
        }
    }
}
