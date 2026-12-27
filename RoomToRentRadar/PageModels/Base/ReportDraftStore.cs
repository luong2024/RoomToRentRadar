using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.PageModels.Base;

public sealed record ReportDraft(
    string AuthorUserId,
    ReportTargetType TargetType,
    string TargetId,
    ReportReason? SelectedReason,
    string Note);

public interface IReportDraftStore
{
    void Save(ReportDraft draft);

    bool TryConsume(string currentUserId, ReportTargetType targetType, string targetId, out ReportDraft? draft);

    void Clear(ReportTargetType targetType, string targetId);

    void ClearForOtherUser(string? currentUserId);

    void ClearAll();
}

public sealed class ReportDraftStore : IReportDraftStore
{
    private readonly object _gate = new();
    private ReportDraft? _pending;

    public void Save(ReportDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.AuthorUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.TargetId);

        lock (_gate)
        {
            _pending = draft with
            {
                AuthorUserId = draft.AuthorUserId.Trim(),
                TargetId = draft.TargetId.Trim(),
                Note = draft.Note ?? string.Empty
            };
        }
    }

    public bool TryConsume(string currentUserId, ReportTargetType targetType, string targetId, out ReportDraft? draft)
    {
        if (string.IsNullOrWhiteSpace(currentUserId))
        {
            draft = null;
            return false;
        }

        var normalizedUserId = currentUserId.Trim();
        lock (_gate)
        {
            if (_pending is null)
            {
                draft = null;
                return false;
            }

            if (!string.Equals(_pending.AuthorUserId, normalizedUserId, StringComparison.Ordinal))
            {
                _pending = null;
                draft = null;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(targetId)
                && _pending.TargetType == targetType
                && string.Equals(_pending.TargetId, targetId.Trim(), StringComparison.Ordinal))
            {
                draft = _pending;
                _pending = null;
                return true;
            }
        }

        draft = null;
        return false;
    }

    public void Clear(ReportTargetType targetType, string targetId)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return;
        }

        var normalizedId = targetId.Trim();
        lock (_gate)
        {
            if (_pending is not null
                && _pending.TargetType == targetType
                && string.Equals(_pending.TargetId, normalizedId, StringComparison.Ordinal))
            {
                _pending = null;
            }
        }
    }

    public void ClearForOtherUser(string? currentUserId)
    {
        lock (_gate)
        {
            if (_pending is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(currentUserId)
                || !string.Equals(_pending.AuthorUserId, currentUserId.Trim(), StringComparison.Ordinal))
            {
                _pending = null;
            }
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            _pending = null;
        }
    }
}
