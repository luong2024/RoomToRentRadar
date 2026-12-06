using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadarUnitTests.Services.Chat;

internal static class ChatTestData
{
    public const string Me = "user-me";
    public const string Other = "user-other";

    public static MessageDto Message(
        string id,
        string senderId,
        DateTime sentAtUtc,
        string? body = null,
        string conversationId = "conv-1",
        string? clientId = null) =>
        new(id, conversationId, senderId, clientId ?? $"client-{id}", body ?? $"Body {id}", sentAtUtc);

    public static ConversationDto Conversation(
        string id = "conv-1",
        string otherName = "Nguyễn Thị Hoa",
        string? preview = "Hello",
        DateTime? lastAtUtc = null,
        int unread = 0,
        bool canSend = true,
        string roomId = "room-1",
        string? cover = null) =>
        new(
            id,
            new ConversationRoomDto(roomId, "Room near ICTU", cover, 2_500_000, ListingStatus.Available),
            new ConversationPartyDto("landlord-1", otherName, UserRole.Landlord),
            preview,
            lastAtUtc,
            unread,
            canSend,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
}
