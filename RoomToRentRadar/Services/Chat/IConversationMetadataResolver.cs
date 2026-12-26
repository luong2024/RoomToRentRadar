using RoomToRentRadar.Models.Chat;

namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// Resolves and caches display metadata (room title, thumbnail, landlord name) for conversations.
/// </summary>
public interface IConversationMetadataResolver
{
    Task<ConversationRoomMetadata> ResolveAsync(string roomId, CancellationToken cancellationToken = default);
}
