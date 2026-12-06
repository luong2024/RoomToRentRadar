namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>
/// Total unread chat messages shown as the Messages tab badge (UC-17 step 4, US14 AC3).
/// Tracks per-conversation counts so opening one conversation removes exactly its share.
/// </summary>
public interface IChatUnreadState
{
    int TotalUnread { get; }

    /// <summary>Raised from any thread when <see cref="TotalUnread"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Replaces the whole picture (after a full list load).</summary>
    void SetAll(IEnumerable<KeyValuePair<string, int>> unreadByConversation);

    /// <summary>Sets one conversation's count (list refresh of a single row).</summary>
    void Set(string conversationId, int unread);

    void Increment(string conversationId);

    void MarkRead(string conversationId);

    bool TryGetUnread(string conversationId, out int unreadCount);

    int GetUnread(string conversationId);

    void Clear();
}
