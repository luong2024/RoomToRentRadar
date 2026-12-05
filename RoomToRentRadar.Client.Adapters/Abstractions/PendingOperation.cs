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

public sealed class PendingOperationDroppedEventArgs(
    PendingOperation operation,
    HttpStatusCode statusCode,
    string? errorResourceKey) : EventArgs
{
    public PendingOperation Operation { get; } = operation;
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string? ErrorResourceKey { get; } = errorResourceKey;
}
