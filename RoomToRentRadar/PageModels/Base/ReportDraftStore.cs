using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.PageModels.Base;

/// <summary>
/// In-memory draft snapshot preserved across the sign-in round-trip when a user's session
/// expires mid-report (US12 / T12.2, US18, BR-AUTH-07, GUARDRAILS §1.5.6).
/// Bound to <see cref="AuthorUserId"/> so a different account signing in after 401 never sees it.
/// </summary>
public sealed record ReportDraft(
    string AuthorUserId,
    ReportTargetType TargetType,
    string TargetId,
    ReportReason? SelectedReason,
    string Note);

/// <summary>
/// Holds at most one pending report draft across <c>//login</c> navigation so Android Shell
/// can safely replace a stale guest Fragment without losing the same user's selected reason and note.
/// </summary>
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

            // GUARDRAILS §1.5.6 / BR-AUTH-07: never restore another account's draft; purge it on account switch.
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
