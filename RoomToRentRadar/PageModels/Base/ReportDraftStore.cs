using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.PageModels.Base;

/// <summary>
/// In-memory draft snapshot preserved across the sign-in round-trip when a user's session
/// expires mid-report (US12 / T12.2, US18, BR-AUTH-07).
/// </summary>
public sealed record ReportDraft(
    ReportTargetType TargetType,
    string TargetId,
    ReportReason? SelectedReason,
    string Note);

/// <summary>
/// Holds at most one pending report draft across <c>//login</c> navigation so Android Shell
/// can safely replace a stale guest Fragment without losing the user's selected reason and note.
/// </summary>
public interface IReportDraftStore
{
    void Save(ReportDraft draft);

    bool TryConsume(ReportTargetType targetType, string targetId, out ReportDraft? draft);

    void Clear(ReportTargetType targetType, string targetId);
}

public sealed class ReportDraftStore : IReportDraftStore
{
    private readonly object _gate = new();
    private ReportDraft? _pending;

    public void Save(ReportDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.TargetId);

        lock (_gate)
        {
            _pending = draft with
            {
                TargetId = draft.TargetId.Trim(),
                Note = draft.Note ?? string.Empty
            };
        }
    }

    public bool TryConsume(ReportTargetType targetType, string targetId, out ReportDraft? draft)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            draft = null;
            return false;
        }

        var normalizedId = targetId.Trim();
        lock (_gate)
        {
            if (_pending is not null
                && _pending.TargetType == targetType
                && string.Equals(_pending.TargetId, normalizedId, StringComparison.Ordinal))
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
}
