using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// In-app notification inbox item (<c>docs/erd.md</c> §4.13, US07, US14, BR-I18N-04).
/// </summary>
public sealed class Notification
{
    public string Id { get; private set; }
    public string UserId { get; private set; }
    public NotificationType Type { get; private set; }
    public string Title { get; private set; }
    public string Body { get; private set; }
    public NotificationTargetType? TargetType { get; private set; }
    public string? TargetId { get; private set; }
    public bool IsRead { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private Notification(
        string id,
        string userId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        bool isRead,
        DateTime createdAtUtc)
    {
        Id = id;
        UserId = userId;
        Type = type;
        Title = title;
        Body = body;
        TargetType = targetType;
        TargetId = targetId;
        IsRead = isRead;
        CreatedAtUtc = createdAtUtc;
    }

    public static Notification Create(
        string id,
        string userId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        DateTime utcNow)
    {
        return BuildValidated(
            id,
            userId,
            type,
            title,
            body,
            targetType,
            targetId,
            isRead: false,
            utcNow);
    }

    public static Notification Rehydrate(
        string id,
        string userId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        bool isRead,
        DateTime createdAtUtc)
    {
        return BuildValidated(
            id,
            userId,
            type,
            title,
            body,
            targetType,
            targetId,
            isRead,
            createdAtUtc);
    }

    public void MarkAsRead()
    {
        IsRead = true;
    }

    private static Notification BuildValidated(
        string id,
        string userId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        bool isRead,
        DateTime createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Notification Id is required.", "VALIDATION_FAILED");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", "VALIDATION_FAILED");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainValidationException("Unsupported notification type.", "VALIDATION_FAILED");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new DomainValidationException("Notification title is required.", "VALIDATION_FAILED");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            throw new DomainValidationException("Notification body is required.", "VALIDATION_FAILED");
        }

        string? normalizedTargetId = null;
        if (targetType.HasValue)
        {
            if (!Enum.IsDefined(targetType.Value))
            {
                throw new DomainValidationException("Unsupported notification target type.", "VALIDATION_FAILED");
            }

            if (string.IsNullOrWhiteSpace(targetId))
            {
                throw new DomainValidationException("TargetId is required when TargetType is specified.", "VALIDATION_FAILED");
            }

            normalizedTargetId = targetId.Trim();
        }
        else if (!string.IsNullOrWhiteSpace(targetId))
        {
            throw new DomainValidationException("TargetType is required when TargetId is specified.", "VALIDATION_FAILED");
        }

        return new Notification(
            id.Trim(),
            userId.Trim(),
            type,
            title.Trim(),
            body.Trim(),
            targetType,
            normalizedTargetId,
            isRead,
            EnsureUtc(createdAtUtc));
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
}
