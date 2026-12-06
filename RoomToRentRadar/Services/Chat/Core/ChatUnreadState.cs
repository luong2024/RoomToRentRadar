namespace RoomToRentRadar.Services.Chat.Core;

public sealed class ChatUnreadState : IChatUnreadState
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _byConversation = new(StringComparer.Ordinal);
    private int _total;

    public int TotalUnread => Volatile.Read(ref _total);

    public event EventHandler? Changed;

    public void SetAll(IEnumerable<KeyValuePair<string, int>> unreadByConversation)
    {
        ArgumentNullException.ThrowIfNull(unreadByConversation);
        Apply(() =>
        {
            _byConversation.Clear();
            foreach (var (id, unread) in unreadByConversation)
            {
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
        Apply(() => _byConversation[conversationId] = _byConversation.GetValueOrDefault(conversationId) + 1);
    }

    public void MarkRead(string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        Apply(() => _byConversation.Remove(conversationId));
    }

    public bool TryGetUnread(string conversationId, out int unreadCount) =>
        throw new NotImplementedException();

    public int GetUnread(string conversationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        lock (_gate)
        {
            return _byConversation.GetValueOrDefault(conversationId);
        }
    }

    public void Clear() => Apply(_byConversation.Clear);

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
