using System.Globalization;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Aggregates;

/// <summary>
/// Persisted AI Assistant conversation owned by an authenticated user (US17, ADR-015, docs/erd.md §4.21).
/// Guest turns are stateless and never create a conversation aggregate.
/// </summary>
public sealed class AssistantConversation
{
    public const int MaxTitleLength = 120;

    public string Id { get; private set; }
    public string UserId { get; private set; }
    public string Title { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }

    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    private AssistantConversation(
        string id,
        string userId,
        string title,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        int version)
    {
        Id = id;
        UserId = userId;
        Title = title;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        Version = version;
    }

    public static AssistantConversation Create(
        string id,
        string userId,
        string title,
        DateTimeOffset nowUtc)
    {
        var normalizedId = ValidateRequired(id, "Conversation Id is required.");
        var normalizedUserId = ValidateRequired(userId, "UserId is required.");
        var normalizedTitle = NormalizeTitle(title);
        var utc = nowUtc.ToUniversalTime();

        return new AssistantConversation(normalizedId, normalizedUserId, normalizedTitle, utc, utc, version: 1);
    }

    public static AssistantConversation Rehydrate(
        string id,
        string userId,
        string title,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        int version)
    {
        var normalizedId = ValidateRequired(id, "Conversation Id is required.");
        var normalizedUserId = ValidateRequired(userId, "UserId is required.");
        var normalizedTitle = NormalizeTitle(title);
        if (version < 1)
        {
            throw new DomainValidationException("Conversation version must be at least 1.");
        }

        return new AssistantConversation(
            normalizedId,
            normalizedUserId,
            normalizedTitle,
            createdAtUtc.ToUniversalTime(),
            updatedAtUtc.ToUniversalTime(),
            version);
    }

    public void Touch(DateTimeOffset nowUtc)
    {
        UpdatedAtUtc = nowUtc.ToUniversalTime();
        Version++;
    }

    private static string ValidateRequired(string value, string message)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(message);
        }

        return value.Trim();
    }

    private static string NormalizeTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Conversation title is required.");
        }

        var trimmed = title.Trim();
        return trimmed.Length <= MaxTitleLength ? trimmed : trimmed[..MaxTitleLength];
    }
}
