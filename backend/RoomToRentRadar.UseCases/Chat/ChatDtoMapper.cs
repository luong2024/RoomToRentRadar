using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.UseCases.Chat;

public static class ChatDtoMapper
{
    public static bool IsParticipant(ChatConversation conversation, Guid userId) =>
        conversation.StudentId == userId || conversation.LandlordId == userId;

    public static ListingChatContext BuildAiContext(Listing listing, IReadOnlyList<ChatMessage> recentMessages)
    {
        var amenities = listing.Amenities
            .Select(a => a.Code.ToString())
            .Distinct()
            .ToList();

        var rules = listing.Rules
            .Select(r => r.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

        ListingChatHouseRulesContext? houseRules = listing.HouseRules is null
            ? null
            : new ListingChatHouseRulesContext(
                listing.HouseRules.QuietHours,
                listing.HouseRules.GuestPolicy,
                listing.HouseRules.CookingRules,
                listing.HouseRules.ParkingRules);

        var history = recentMessages
            .Select(m => new ChatContextMessage(m.SenderRole, m.SenderName, m.Content))
            .ToList();

        return new ListingChatContext(
            listing.Id,
            listing.Title,
            listing.Description,
            listing.Price,
            listing.Deposit,
            listing.AreaM2,
            listing.RoomType,
            listing.Bedrooms,
            listing.Address,
            listing.Status,
            string.IsNullOrWhiteSpace(listing.LandlordName) ? "Chủ nhà" : listing.LandlordName,
            amenities,
            rules,
            houseRules,
            history);
    }

    public static ChatConversationDto MapConversation(ChatConversation conversation)
    {
        var listing = conversation.Listing;
        var thumbnail = listing?.Photos
            .OrderByDescending(p => p.IsCover)
            .ThenBy(p => p.SortOrder)
            .Select(p => p.ThumbUrl ?? p.Url)
            .FirstOrDefault();

        var landlordName = !string.IsNullOrWhiteSpace(conversation.Landlord?.DisplayName)
            ? conversation.Landlord.DisplayName
            : (!string.IsNullOrWhiteSpace(listing?.LandlordName) ? listing.LandlordName : "Chủ nhà");

        return new ChatConversationDto(
            conversation.Id,
            conversation.ListingId,
            listing?.Title ?? "Phòng trọ",
            listing?.Price ?? 0,
            listing?.Address ?? string.Empty,
            thumbnail,
            conversation.StudentId,
            conversation.Student?.DisplayName ?? "Sinh viên",
            conversation.LandlordId,
            landlordName,
            conversation.Status,
            conversation.HandoffReason,
            conversation.HandoffRequestedAt,
            conversation.LastMessageAt,
            conversation.CreatedAt);
    }

    public static ChatMessageDto MapMessage(ChatMessage message) =>
        new(
            message.Id,
            message.ConversationId,
            message.SenderRole,
            message.SenderUserId,
            message.SenderName,
            message.Content,
            message.SuggestedHandoff,
            message.CreatedAt);
}
