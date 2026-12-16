using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Persisted 2-phase confirmation record for a mutating AI Assistant action (US17 AC5, BR-AI-02, BR-AI-03, docs/erd.md §4.23).
/// Enforces single-use transitions, creator-only ownership, and TTL expiration.
/// </summary>
public sealed class AssistantPendingAction
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);

    public string Id { get; private set; }
    public string ConversationId { get; private set; }
    public string UserId { get; private set; }
    public AssistantEffectiveRole EffectiveRole { get; private set; }
    public string ToolName { get; private set; }
    public string ArgumentsJson { get; private set; }
    public string PreviewTitle { get; private set; }
    public string PreviewSummary { get; private set; }
    public string ChangesJson { get; private set; }
    public string TargetEntityId { get; private set; }
    public string? TargetConcurrencyToken { get; private set; }
    public AssistantPendingActionStatus Status { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? ResolvedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private AssistantPendingAction(
        string id,
        string conversationId,
        string userId,
        AssistantEffectiveRole effectiveRole,
        string toolName,
        string argumentsJson,
        string previewTitle,
        string previewSummary,
        string changesJson,
        string targetEntityId,
        string? targetConcurrencyToken,
        AssistantPendingActionStatus status,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? resolvedAtUtc,
        DateTimeOffset createdAtUtc,
        int version)
    {
        Id = id;
        ConversationId = conversationId;
        UserId = userId;
        EffectiveRole = effectiveRole;
        ToolName = toolName;
        ArgumentsJson = argumentsJson;
        PreviewTitle = previewTitle;
        PreviewSummary = previewSummary;
        ChangesJson = changesJson;
        TargetEntityId = targetEntityId;
        TargetConcurrencyToken = targetConcurrencyToken;
        Status = status;
        ExpiresAtUtc = expiresAtUtc;
        ResolvedAtUtc = resolvedAtUtc;
        CreatedAtUtc = createdAtUtc;
        Version = version;
    }

    public static AssistantPendingAction Create(
        string id,
        string conversationId,
        string userId,
        AssistantEffectiveRole effectiveRole,
        string toolName,
        string argumentsJson,
        string previewTitle,
        string previewSummary,
        string changesJson,
        string targetEntityId,
        string? targetConcurrencyToken,
        DateTimeOffset createdAtUtc,
        TimeSpan? ttl = null)
    {
        if (effectiveRole == AssistantEffectiveRole.Guest)
        {
            throw new AiToolForbiddenException("Guests cannot create mutating AI actions.");
        }

        if (!Enum.IsDefined(effectiveRole))
        {
            throw new DomainValidationException("Invalid effective role.");
        }

        var duration = ttl ?? DefaultTtl;
        if (duration <= TimeSpan.Zero)
        {
            throw new DomainValidationException("Pending action TTL must be positive.");
        }

        var utcCreated = createdAtUtc.ToUniversalTime();
        return new AssistantPendingAction(
            Require(id, "Pending action Id is required."),
            Require(conversationId, "ConversationId is required."),
            Require(userId, "UserId is required."),
            effectiveRole,
            Require(toolName, "ToolName is required."),
            Require(argumentsJson, "ArgumentsJson is required."),
            Require(previewTitle, "PreviewTitle is required."),
            Require(previewSummary, "PreviewSummary is required."),
            Require(changesJson, "ChangesJson is required."),
            Require(targetEntityId, "TargetEntityId is required."),
            string.IsNullOrWhiteSpace(targetConcurrencyToken) ? null : targetConcurrencyToken.Trim(),
            AssistantPendingActionStatus.Pending,
            utcCreated.Add(duration),
            resolvedAtUtc: null,
            utcCreated,
            version: 1);
    }

    public static AssistantPendingAction Rehydrate(
        string id,
        string conversationId,
        string userId,
        AssistantEffectiveRole effectiveRole,
        string toolName,
        string argumentsJson,
        string previewTitle,
        string previewSummary,
        string changesJson,
        string targetEntityId,
        string? targetConcurrencyToken,
        AssistantPendingActionStatus status,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset? resolvedAtUtc,
        DateTimeOffset createdAtUtc,
        int version)
    {
        if (version < 1)
        {
            throw new DomainValidationException("Pending action version must be at least 1.");
        }

        return new AssistantPendingAction(
            Require(id, "Pending action Id is required."),
            Require(conversationId, "ConversationId is required."),
            Require(userId, "UserId is required."),
            effectiveRole,
            Require(toolName, "ToolName is required."),
            Require(argumentsJson, "ArgumentsJson is required."),
            Require(previewTitle, "PreviewTitle is required."),
            Require(previewSummary, "PreviewSummary is required."),
            Require(changesJson, "ChangesJson is required."),
            Require(targetEntityId, "TargetEntityId is required."),
            string.IsNullOrWhiteSpace(targetConcurrencyToken) ? null : targetConcurrencyToken.Trim(),
            status,
            expiresAtUtc.ToUniversalTime(),
            resolvedAtUtc?.ToUniversalTime(),
            createdAtUtc.ToUniversalTime(),
            version);
    }

    /// <summary>BR-AI-02: Validates ownership, Pending state, and TTL before executing the mutating use case.</summary>
    public void EnsureCanConfirm(string actorUserId, DateTimeOffset nowUtc)
    {
        EnsureOwner(actorUserId);

        if (Status == AssistantPendingActionStatus.Expired)
        {
            throw new AiActionExpiredException("This pending AI action has expired.");
        }

        if (Status != AssistantPendingActionStatus.Pending)
        {
            throw new AiActionAlreadyResolvedException($"Pending action '{Id}' is already {Status}.");
        }

        if (nowUtc.ToUniversalTime() > ExpiresAtUtc)
        {
            throw new AiActionExpiredException("This pending AI action has expired.");
        }
    }

    /// <summary>BR-AI-02: Marks the action Confirmed after the underlying UseCase succeeds (single-use).</summary>
    public void Confirm(string actorUserId, DateTimeOffset nowUtc)
    {
        EnsureCanConfirm(actorUserId, nowUtc);
        Status = AssistantPendingActionStatus.Confirmed;
        ResolvedAtUtc = nowUtc.ToUniversalTime();
        Version++;
    }

    /// <summary>BR-AI-02: Cancels a Pending action; only the creator may cancel.</summary>
    public void Cancel(string actorUserId, DateTimeOffset nowUtc)
    {
        EnsureOwner(actorUserId);

        if (Status != AssistantPendingActionStatus.Pending)
        {
            throw new AiActionAlreadyResolvedException($"Pending action '{Id}' is already {Status}.");
        }

        Status = AssistantPendingActionStatus.Cancelled;
        ResolvedAtUtc = nowUtc.ToUniversalTime();
        Version++;
    }

    /// <summary>Transitions an elapsed Pending action to Expired.</summary>
    public void MarkExpired(DateTimeOffset nowUtc)
    {
        if (Status != AssistantPendingActionStatus.Pending)
        {
            return;
        }

        Status = AssistantPendingActionStatus.Expired;
        ResolvedAtUtc = nowUtc.ToUniversalTime();
        Version++;
    }

    private void EnsureOwner(string actorUserId)
    {
        if (string.IsNullOrWhiteSpace(actorUserId) ||
            !string.Equals(UserId, actorUserId.Trim(), StringComparison.Ordinal))
        {
            throw new AiToolForbiddenException("You do not have permission to resolve this pending AI action.");
        }
    }

    private static string Require(string value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(message);
        }

        return value.Trim();
    }
}
