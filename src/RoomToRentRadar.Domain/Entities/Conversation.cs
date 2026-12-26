using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// A private, room-specific conversation between a tenant and the room's landlord.
/// </summary>
public sealed class Conversation
{
    private Conversation()
    {
    }

    public string Id { get; private set; } = string.Empty;
    public string RoomId { get; private set; } = string.Empty;
    public Guid TenantId { get; private set; }
    public Guid LandlordId { get; private set; }
    public string? LastMessageId { get; private set; }
    public string? LastMessageContent { get; private set; }
    public DateTimeOffset? LastMessageAt { get; private set; }
    public long LastSequence { get; private set; }
    public long TenantLastReadSequence { get; private set; }
    public long LandlordLastReadSequence { get; private set; }
    public long? TenantDeletedThrough { get; private set; }
    public long? LandlordDeletedThrough { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Conversation Create(string roomId, Guid tenantId, Guid landlordId, DateTimeOffset utcNow)
    {
        var canonicalRoomId = ValidateRoomId(roomId);
        ValidateParticipants(tenantId, landlordId);

        return new Conversation
        {
            Id = BuildId(canonicalRoomId, tenantId, landlordId),
            RoomId = canonicalRoomId,
            TenantId = tenantId,
            LandlordId = landlordId,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    public static Conversation Reconstitute(
        string id,
        string roomId,
        Guid tenantId,
        Guid landlordId,
        string? lastMessageId,
        string? lastMessageContent,
        DateTimeOffset? lastMessageAt,
        long lastSequence,
        long tenantLastReadSequence,
        long landlordLastReadSequence,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        long? tenantDeletedThrough = null,
        long? landlordDeletedThrough = null)
    {
        var canonicalRoomId = ValidateRoomId(roomId);
        ValidateParticipants(tenantId, landlordId);
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidConversationException("Conversation identifier is required.");
        }

        if (lastSequence < 0 || tenantLastReadSequence < 0 || landlordLastReadSequence < 0 ||
            tenantLastReadSequence > lastSequence || landlordLastReadSequence > lastSequence ||
            tenantDeletedThrough is < 0 || tenantDeletedThrough > lastSequence ||
            landlordDeletedThrough is < 0 || landlordDeletedThrough > lastSequence)
        {
            throw new InvalidConversationException("Conversation sequence values are invalid.");
        }

        return new Conversation
        {
            Id = id,
            RoomId = canonicalRoomId,
            TenantId = tenantId,
            LandlordId = landlordId,
            LastMessageId = lastMessageId,
            LastMessageContent = lastMessageContent,
            LastMessageAt = lastMessageAt,
            LastSequence = lastSequence,
            TenantLastReadSequence = tenantLastReadSequence,
            LandlordLastReadSequence = landlordLastReadSequence,
            TenantDeletedThrough = tenantDeletedThrough,
            LandlordDeletedThrough = landlordDeletedThrough,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt
        };
    }

    public bool IsParticipant(Guid userId) => userId != Guid.Empty && (TenantId == userId || LandlordId == userId);

    public Guid GetOtherParticipant(Guid userId)
    {
        if (TenantId == userId)
        {
            return LandlordId;
        }

        if (LandlordId == userId)
        {
            return TenantId;
        }

        throw new ConversationAccessDeniedException("Only a conversation participant can access the other participant.");
    }

    public long GetLastReadSequence(Guid userId) => userId switch
    {
        _ when userId == TenantId => TenantLastReadSequence,
        _ when userId == LandlordId => LandlordLastReadSequence,
        _ => throw new ConversationAccessDeniedException("Only a conversation participant has a read position.")
    };

    public long? GetDeletedThrough(Guid userId) => userId switch
    {
        _ when userId == TenantId => TenantDeletedThrough,
        _ when userId == LandlordId => LandlordDeletedThrough,
        _ => throw new ConversationAccessDeniedException("Only a conversation participant can delete it.")
    };

    public void DeleteFor(Guid userId, long sequence)
    {
        var deletedThrough = Math.Max(GetDeletedThrough(userId) ?? 0, sequence);
        if (sequence < 0 || sequence > LastSequence)
        {
            throw new InvalidConversationException("The deletion position must be within the conversation message range.");
        }

        if (userId == TenantId)
        {
            TenantDeletedThrough = deletedThrough;
            TenantLastReadSequence = Math.Max(TenantLastReadSequence, deletedThrough);
        }
        else
        {
            LandlordDeletedThrough = deletedThrough;
            LandlordLastReadSequence = Math.Max(LandlordLastReadSequence, deletedThrough);
        }
    }

    public void UpdateLastMessage(Message message, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.ConversationId != Id)
        {
            throw new InvalidConversationException("The message belongs to a different conversation.");
        }

        if (!IsParticipant(message.SenderId))
        {
            throw new ConversationAccessDeniedException("Only a conversation participant can send a message.");
        }

        if (message.Sequence != checked(LastSequence + 1))
        {
            throw new InvalidConversationException("Message sequence must be the next sequence in the conversation.");
        }

        LastMessageId = message.Id;
        LastMessageContent = message.Content;
        LastMessageAt = message.SentAt;
        LastSequence = message.Sequence;
        UpdatedAt = utcNow;
    }

    public bool MarkAsRead(Guid userId, long sequence, DateTimeOffset utcNow)
    {
        if (!IsParticipant(userId))
        {
            throw new ConversationAccessDeniedException("Only a conversation participant can mark it as read.");
        }

        if (sequence < 0 || sequence > LastSequence)
        {
            throw new InvalidConversationException("The read sequence must be within the conversation message range.");
        }

        if (sequence <= GetLastReadSequence(userId))
        {
            return false;
        }

        if (userId == TenantId)
        {
            TenantLastReadSequence = sequence;
        }
        else
        {
            LandlordLastReadSequence = sequence;
        }

        UpdatedAt = utcNow;
        return true;
    }

    public static string BuildId(string roomId, Guid tenantId, Guid landlordId)
    {
        var canonicalRoomId = ValidateRoomId(roomId);
        ValidateParticipants(tenantId, landlordId);
        var value = $"{canonicalRoomId.ToUpperInvariant()}|{tenantId:D}|{landlordId:D}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return $"conversation-{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static string ValidateRoomId(string? roomId)
    {
        var canonicalRoomId = roomId?.Trim();
        if (string.IsNullOrWhiteSpace(canonicalRoomId))
        {
            throw new InvalidConversationException("Room identifier is required.");
        }

        return canonicalRoomId;
    }

    private static void ValidateParticipants(Guid tenantId, Guid landlordId)
    {
        if (tenantId == Guid.Empty || landlordId == Guid.Empty)
        {
            throw new InvalidConversationException("Tenant and landlord identifiers are required.");
        }

        if (tenantId == landlordId)
        {
            throw new InvalidConversationException("A user cannot create a conversation with themselves.");
        }
    }
}
