namespace RoomToRentRadar.Shared.Chat;

public sealed record ChatConversationDto(
    Guid Id,
    Guid ListingId,
    string ListingTitle,
    long ListingPrice,
    string ListingAddress,
    string? ListingThumbnailUrl,
    Guid StudentId,
    string StudentName,
    Guid? LandlordId,
    string LandlordName,
    ChatConversationStatus Status,
    string? HandoffReason,
    DateTime? HandoffRequestedAt,
    DateTime LastMessageAt,
    DateTime CreatedAt);
