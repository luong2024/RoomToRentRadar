using System.Net;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

public enum PendingOperationKind
{
    AddFavourite = 0,
    RemoveFavourite = 1
}

/// <summary>
/// Offline mutation queued in <c>PendingOperations</c> (erd.md §5, ADR-004).
/// One row per room; later writes supersede earlier ones or cancel out add-then-remove pairs.
/// </summary>
public sealed record PendingOperation(
    string Id,
    PendingOperationKind Kind,
    string RoomId,
    string IdempotencyKey,
    DateTimeOffset CreatedAtUtc,
    int Attempts);

public sealed record PendingOperationDroppedEventArgs(
    PendingOperation Operation,
    HttpStatusCode StatusCode,
    string? ErrorResourceKey);
