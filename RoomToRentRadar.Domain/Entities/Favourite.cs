using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Represents a room saved by a user (<c>docs/erd.md</c> §4.9, US06, BR-FAV-01..04).
/// </summary>
public sealed class Favourite
{
    /// <summary>BR-FAV-01: maximum number of saved rooms per user.</summary>
    public const int MaxFavouritesPerUser = 200;

    public string UserId { get; private set; }
    public string RoomId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public Favourite(string userId, string roomId, DateTime createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.");
        }

        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new DomainValidationException("RoomId is required.");
        }

        UserId = userId.Trim();
        RoomId = roomId.Trim();
        CreatedAtUtc = createdAtUtc.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc)
            : createdAtUtc.ToUniversalTime();
    }
}
