namespace RoomToRentRadar.Shared.Chat;

public sealed record ChatConversationSummaryDto(
    Guid Id,
    Guid ListingId,
    string ListingTitle,
    string? ListingThumbnailUrl,
    Guid StudentId,
    string StudentName,
    Guid? LandlordId,
    string LandlordName,
    ChatConversationStatus Status,
    string? HandoffReason,
    DateTime? HandoffRequestedAt,
    string? LastMessagePreview,
    ChatSenderRole? LastMessageRole,
    DateTime LastMessageAt);
