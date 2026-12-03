using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Mappers;

/// <summary>
/// Maps chat domain entities and projections to <c>openapi.yaml</c> response DTOs (US14).
/// </summary>
public static class ChatMapper
{
    public static ConversationDto ToDto(
        ConversationSummaryRow row,
        IPhotoStoragePort photoStorage,
        DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(photoStorage);

        var coverThumbUrl = string.IsNullOrWhiteSpace(row.RoomCoverThumbPath)
            ? null
            : photoStorage.GetPublicUrl(row.RoomCoverThumbPath);

        var room = new ConversationRoomDto(
            Id: row.RoomId,
            Title: row.RoomTitle,
            CoverThumbUrl: coverThumbUrl,
            MonthlyRentVnd: row.RoomMonthlyRentVnd,
            Status: row.RoomStatus);

        var otherParty = new ConversationPartyDto(
            Id: row.OtherPartyId,
            DisplayName: row.OtherPartyDisplayName,
            Role: row.OtherPartyRole);

        var canSend = Conversation.CanSendMessages(row.RoomStatus, row.RoomLastUpdatedAtUtc, utcNow);

        return new ConversationDto(
            Id: row.ConversationId,
            Room: room,
            OtherParty: otherParty,
            LastMessagePreview: row.LastMessagePreview,
            LastMessageAtUtc: row.LastMessageAtUtc,
            UnreadCount: row.UnreadCount,
            CanSend: canSend,
            CreatedAtUtc: row.CreatedAtUtc);
    }

    public static MessageDto ToDto(Message message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return new MessageDto(
            Id: message.Id,
            ConversationId: message.ConversationId,
            SenderId: message.SenderId,
            ClientMessageId: message.ClientMessageId,
            Body: message.Body,
            SentAtUtc: message.SentAtUtc);
    }
}
