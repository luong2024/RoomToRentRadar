using System.Collections.Concurrent;
using RoomToRentRadar.Models.Chat;
using RoomToRentRadar.Services.RoomDetails;

namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// Supplies the room-facing context of a conversation without coupling chat
/// presentation to the room-detail API or repeatedly loading the same room.
/// </summary>
public sealed class ConversationMetadataResolver(IRoomDetailService roomDetailService) : IConversationMetadataResolver
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    public async Task<ConversationRoomMetadata> ResolveAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var normalizedRoomId = roomId?.Trim() ?? string.Empty;
        if (normalizedRoomId.Length == 0)
        {
            return CreateFallback(string.Empty);
        }

        if (_cache.TryGetValue(normalizedRoomId, out var cached) && cached.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return cached.Metadata;
        }

        try
        {
            var room = await roomDetailService.GetRoomDetailAsync(normalizedRoomId, cancellationToken);
            var metadata = room is null
                ? CreateFallback(normalizedRoomId)
                : new ConversationRoomMetadata(
                    normalizedRoomId,
                    string.IsNullOrWhiteSpace(room.Title) ? "Room" : room.Title,
                    room.ImageUrls.FirstOrDefault(),
                    string.IsNullOrWhiteSpace(room.LandlordName) ? null : room.LandlordName,
                    room.FormattedPrice);
            _cache[normalizedRoomId] = new CacheEntry(metadata, DateTimeOffset.UtcNow.Add(CacheLifetime));
            return metadata;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return _cache.TryGetValue(normalizedRoomId, out cached)
                ? cached.Metadata
                : CreateFallback(normalizedRoomId);
        }
    }

    private static ConversationRoomMetadata CreateFallback(string roomId) =>
        new(roomId, "Room", null, null, null);

    private sealed record CacheEntry(ConversationRoomMetadata Metadata, DateTimeOffset ExpiresAt);
}
