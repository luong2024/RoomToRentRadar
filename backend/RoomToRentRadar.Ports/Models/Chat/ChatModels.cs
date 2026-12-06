using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.Ports.Models.Chat;

public sealed class ChatAiOptions
{
    public const string SectionName = "ChatAi";

    public string GeminiApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.5-flash-lite";
    public int TimeoutSeconds { get; set; } = 12;
    public int HistoryMessageLimit { get; set; } = 12;
    public int MaxOutputTokens { get; set; } = 450;
    public int RateLimitPerMinute { get; set; } = 20;
}

public sealed record ListingChatHouseRulesContext(
    string QuietHours,
    string GuestPolicy,
    string CookingRules,
    string ParkingRules);

public sealed record ChatContextMessage(
    ChatSenderRole Role,
    string SenderName,
    string Content);

public sealed record ListingChatContext(
    Guid ListingId,
    string Title,
    string Description,
    long Price,
    long Deposit,
    double AreaM2,
    RoomType RoomType,
    int Bedrooms,
    string Address,
    ListingStatus Status,
    string LandlordName,
    IReadOnlyList<string> Amenities,
    IReadOnlyList<string> Rules,
    ListingChatHouseRulesContext? HouseRules,
    IReadOnlyList<ChatContextMessage> RecentMessages);

public sealed record AiChatReply(
    string Content,
    bool SuggestHandoff,
    string? HandoffReason = null);
