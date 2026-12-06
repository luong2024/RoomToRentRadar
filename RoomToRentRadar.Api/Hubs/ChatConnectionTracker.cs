namespace RoomToRentRadar.Api.Hubs;

/// <summary>
/// Thread-safe in-process registry of active SignalR connections per user
/// used to decide whether a recipient is online or needs offline FCM push fallback
/// (US14 AC2, ADR-009, ADR-013).
/// </summary>
public sealed class ChatConnectionTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<string, HashSet<string>> _connectionsByUser = new(StringComparer.Ordinal);

    public void AddConnection(string userId, string connectionId)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        lock (_gate)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
            {
                connections = new HashSet<string>(StringComparer.Ordinal);
                _connectionsByUser[userId] = connections;
            }

            connections.Add(connectionId);
        }
    }

    public void RemoveConnection(string userId, string connectionId)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(connectionId))
        {
            return;
        }

        lock (_gate)
        {
            if (!_connectionsByUser.TryGetValue(userId, out var connections))
            {
                return;
            }

            connections.Remove(connectionId);
            if (connections.Count == 0)
            {
                _connectionsByUser.Remove(userId);
            }
        }
    }

    public bool HasActiveConnections(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return false;
        }

        lock (_gate)
        {
            return _connectionsByUser.TryGetValue(userId, out var connections) && connections.Count > 0;
        }
    }
}
