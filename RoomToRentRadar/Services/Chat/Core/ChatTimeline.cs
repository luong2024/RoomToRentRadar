using System.Collections.ObjectModel;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>
/// Pure model of the message list: oldest at the top, day separators, de-duplicated by
/// <c>ClientMessageId</c> (BR-CHT-04) so the SignalR echo of my own send never shows twice.
/// Mutations are targeted (append / prepend) so the bound list keeps its scroll position.
/// </summary>
public sealed class ChatTimeline
{
    private string _myUserId;
    private readonly Func<DateTime, DateTime> _toLocal;
    private readonly Dictionary<string, ChatTimelineItem> _byClientId = new(StringComparer.Ordinal);

    public ChatTimeline(string? myUserId = null, Func<DateTime, DateTime>? toLocal = null)
    {
        _myUserId = myUserId ?? string.Empty;
        _toLocal = toLocal ?? (static utc => utc.ToLocalTime());
    }

    public ObservableCollection<ChatTimelineItem> Items { get; } = [];

    public bool HasMessages => _byClientId.Count > 0;

    /// <summary>Replaces everything with an ascending (oldest first) list for the given viewer.</summary>
    public void Reset(string myUserId, IEnumerable<MessageDto> ascending)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(myUserId);
        ArgumentNullException.ThrowIfNull(ascending);
        _myUserId = myUserId;
        Items.Clear();
        _byClientId.Clear();
        foreach (var dto in ascending)
        {
            Append(ChatTimelineItem.FromDto(dto, IsMine(dto), _toLocal));
        }
    }

    /// <summary>
    /// Adds a message from the hub or a refetch. Returns the affected row, or null when it was already shown.
    /// A pending/failed local copy with the same client id is promoted to Sent instead of duplicated.
    /// </summary>
    public ChatTimelineItem? AppendIncoming(MessageDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (_byClientId.TryGetValue(dto.ClientMessageId, out var existing))
        {
            if (existing.Status == ChatMessageStatus.Sent)
            {
                return null;
            }

            existing.ApplyServerCopy(dto);
            return existing;
        }

        var item = ChatTimelineItem.FromDto(dto, IsMine(dto), _toLocal);
        Append(item);
        return item;
    }

    public ChatTimelineItem AppendPending(string clientMessageId, string body, DateTime nowUtc)
    {
        var item = ChatTimelineItem.CreatePending(clientMessageId, body, nowUtc, _toLocal);
        Append(item);
        return item;
    }

    public ChatTimelineItem? Find(string clientMessageId) =>
        _byClientId.GetValueOrDefault(clientMessageId);

    public void MarkSent(string clientMessageId, MessageDto serverCopy)
    {
        if (_byClientId.TryGetValue(clientMessageId, out var item))
        {
            item.ApplyServerCopy(serverCopy);
        }
    }

    public void MarkNotSent(string clientMessageId)
    {
        if (_byClientId.TryGetValue(clientMessageId, out var item) && item.Status != ChatMessageStatus.Sent)
        {
            item.Status = ChatMessageStatus.NotSent;
        }
    }

    public void MarkSending(string clientMessageId)
    {
        if (_byClientId.TryGetValue(clientMessageId, out var item) && item.Status == ChatMessageStatus.NotSent)
        {
            item.Status = ChatMessageStatus.Sending;
        }
    }

    /// <summary>
    /// Inserts an older page (ascending) above the current rows.
    /// Returns how many rows were added net of a removed duplicate separator.
    /// </summary>
    public int PrependOlder(IReadOnlyList<MessageDto> ascending)
    {
        ArgumentNullException.ThrowIfNull(ascending);
        var fresh = ascending.Where(m => !_byClientId.ContainsKey(m.ClientMessageId)).ToList();
        if (fresh.Count == 0)
        {
            return 0;
        }

        var before = Items.Count;
        var rows = new List<ChatTimelineItem>(fresh.Count + 4);
        ChatTimelineItem? previous = null;
        foreach (var dto in fresh)
        {
            var item = ChatTimelineItem.FromDto(dto, IsMine(dto), _toLocal);
            if (previous is null || previous.LocalDate != item.LocalDate)
            {
                rows.Add(ChatTimelineItem.CreateSeparator(item.LocalDate));
            }
            else if (previous.IsMine == item.IsMine)
            {
                previous.ShowMeta = false;
            }

            rows.Add(item);
            _byClientId[item.ClientMessageId] = item;
            previous = item;
        }

        // Join with the existing top: same day => one separator; same sender => one run.
        var firstExisting = Items.FirstOrDefault(i => i.IsMessage);
        if (firstExisting is not null && previous is not null && firstExisting.LocalDate == previous.LocalDate)
        {
            if (Items.Count > 0 && Items[0].IsSeparator)
            {
                Items.RemoveAt(0);
            }

            if (previous.IsMine == firstExisting.IsMine)
            {
                previous.ShowMeta = false;
            }
        }

        for (var i = 0; i < rows.Count; i++)
        {
            Items.Insert(i, rows[i]);
        }

        return Items.Count - before;
    }

    /// <summary>The other party read up to <paramref name="lastReadAtUtc"/> (hub <c>ConversationRead</c>).</summary>
    public void MarkReadUpTo(DateTime lastReadAtUtc)
    {
        var limit = DateTime.SpecifyKind(lastReadAtUtc, DateTimeKind.Utc);
        foreach (var item in Items)
        {
            if (item is { IsMineMessage: true, Status: ChatMessageStatus.Sent, IsRead: false } && item.SentAtUtc <= limit)
            {
                item.IsRead = true;
            }
        }
    }

    public void RefreshLocalized()
    {
        foreach (var item in Items)
        {
            item.RefreshLocalized();
        }
    }

    private bool IsMine(MessageDto dto) => string.Equals(dto.SenderId, _myUserId, StringComparison.Ordinal);

    private void Append(ChatTimelineItem item)
    {
        var last = Items.LastOrDefault(i => i.IsMessage);
        if (last is null || last.LocalDate != item.LocalDate)
        {
            Items.Add(ChatTimelineItem.CreateSeparator(item.LocalDate));
        }
        else if (last.IsMine == item.IsMine)
        {
            last.ShowMeta = false;
        }

        item.ShowMeta = true;
        Items.Add(item);
        _byClientId[item.ClientMessageId] = item;
    }
}
