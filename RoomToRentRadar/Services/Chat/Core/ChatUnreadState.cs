namespace RoomToRentRadar.Services.Chat.Core;

public sealed class ChatUnreadState : IChatUnreadState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _byConversation = new(StringComparer.Ordinal);
    private readonly HashSet<string> _trackedIds = new(StringComparer.Ordinal);
    private int _total;

    public int TotalUnread => Volatile.Read(ref _total);

    public event EventHandler? Changed;

    public void SetAll(IEnumerable<KeyValuePair<string, int>> unreadByConversation)
    {
        ArgumentNullException.ThrowIfNull(unreadByConversation);
        Apply(() =>
        {
            _byConversation.Clear();
            _trackedIds.Clear();
            foreach (var (id, unread) in unreadByConversation)
            {
                _trackedIds.Add(id);
                if (unread > 0)
                {
                    _byConversation[id] = unread;
                }
            }
        });
    }

    public void Set(string conversationId, int unread)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Apply(() =>
        {
            _trackedIds.Add(conversationId);
            if (unread > 0)
            {
                _byConversation[conversationId] = unread;
            }
            else
            {
                _byConversation.Remove(conversationId);
            }
        });
    }

    public void Increment(string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Apply(() =>
        {
            _trackedIds.Add(conversationId);
            _byConversation[conversationId] = _byConversation.GetValueOrDefault(conversationId) + 1;
        });
    }

    public void MarkRead(string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Apply(() =>
        {
            _trackedIds.Add(conversationId);
            _byConversation.Remove(conversationId);
        });
    }

    public bool TryGetUnread(string conversationId, out int unreadCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        lock (_gate)
        {
            if (!_trackedIds.Contains(conversationId))
            {
                unreadCount = 0;
                return false;
            }

            unreadCount = _byConversation.GetValueOrDefault(conversationId);
            return true;
        }
    }

    public void Clear() => Apply(() =>
    {
        _byConversation.Clear();
        _trackedIds.Clear();
    });

    private void Apply(Action mutate)
    {
        bool changed;
        lock (_gate)
        {
            mutate();
            var next = _byConversation.Values.Sum();
            changed = next != _total;
            Volatile.Write(ref _total, next);
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
