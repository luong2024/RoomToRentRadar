using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Common;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public sealed record RentalContractUpload(string MediaType, byte[] Content);
public sealed record RentalConfirmationPage(IReadOnlyList<RentalConfirmationRequest> Items, string? NextCursor);

public sealed class RentalConfirmationService(
    IRoomRepository rooms, IRentalConfirmationRepository repository, IRentalContractStorage storage, TimeProvider clock,
    IRentalProviderContactDirectory contacts, IUserReader users)
{
    public const int MaxContractBytes = 5 * 1024 * 1024;

    public async Task<RentalConfirmationRequest> SubmitAsync(
        Guid userId, Guid? requestId, Guid key, string? roomId, DateOnly? moveInDate,
        int? expectedVersion, RentalContractUpload? upload, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        roomId = roomId?.Trim();
        var operationId = OperationId(userId, requestId, key);
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            roomId, moveInDate, expectedVersion, upload?.MediaType,
            ContentHash = upload is null ? null : Convert.ToHexString(SHA256.HashData(upload.Content))
        })));
        var existing = await repository.FindSubmissionAsync(userId, operationId, cancellationToken);
        if (ReplayIfClaimed(existing, fingerprint) is { } replay)
            return replay;

        StoredRentalConfirmation? previous = null;
        if (requestId.HasValue)
        {
            previous = await FindAsync(userId, requestId.Value, cancellationToken);
            var conflict = previous.Request.SubmissionVersion != expectedVersion ? "stale_version"
                : previous.Request.Status != RentalConfirmationRequest.NeedsMoreInformation ? "invalid_status" : null;
            if (conflict is not null)
            {
                existing = await repository.FindSubmissionAsync(userId, operationId, cancellationToken);
                if (ReplayIfClaimed(existing, fingerprint) is { } conflictReplay)
                    return conflictReplay;
                throw new RentalConfirmationException(409, conflict);
            }
        }

        if ((roomId is not null || previous is null) && string.IsNullOrWhiteSpace(roomId))
            throw new RentalConfirmationException(400, "required", "roomId");
        var effectiveDate = moveInDate ?? previous?.Request.MoveInDate
            ?? throw new RentalConfirmationException(400, "required", "moveInDate");
        if (effectiveDate > BusinessTime.ToBusinessDate(now))
            throw new RentalConfirmationException(400, "future_date", "moveInDate");
        if (upload is null && previous is null)
            throw new RentalConfirmationException(400, "required", "contract");

        var roomSnapshot = previous?.Request.Room;
        if (roomSnapshot is null || roomId is not null && roomId != roomSnapshot.RoomId)
        {
            var room = await rooms.GetByIdAsync(roomId!, cancellationToken)
                ?? throw new RentalConfirmationException(400, "room_not_found", "roomId");
            roomSnapshot = new(room.Id, room.Title, room.IsDisplayable ? room.Address : null);
        }

        var route = contacts.FindByRoomId(roomSnapshot.RoomId);
        var reviewerId = route?.LandlordUserId is { } candidate &&
            await users.GetByIdAsync(candidate, cancellationToken) is { Role: UserRole.Landlord, IsActive: true }
                ? candidate : (Guid?)null;
        var blobKey = upload is null ? null : Guid.NewGuid().ToString("N");
        var submission = await repository.ReserveAsync(
            userId, operationId, fingerprint, blobKey, clock.GetUtcNow().AddMinutes(10), cancellationToken);
        if (submission.Result is not null)
            return Replay(submission, fingerprint);

        var contract = upload is null
            ? previous!.Request.Contract
            : new RentalContractReference(blobKey!, upload.MediaType, upload.Content.Length);
        var request = previous is null
            ? new RentalConfirmationRequest(Guid.NewGuid(), userId, roomSnapshot, effectiveDate, now, now,
                RentalConfirmationRequest.PendingConfirmation, 1, contract)
            : previous.Request.Resubmit(roomSnapshot, effectiveDate, contract, now);
        request = request with { ReviewerId = reviewerId, UnitLabel = route?.UnitLabel };

        if (upload is not null)
        {
            using var uploadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            uploadTimeout.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                await storage.StoreAsync(blobKey!, upload.MediaType, upload.Content, uploadTimeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                await repository.AbandonAsync(userId, submission, cancellationToken);
                throw new RentalConfirmationException(503, "storage_unavailable");
            }
            catch (RentalConfirmationException)
            {
                await repository.AbandonAsync(userId, submission, cancellationToken);
                throw;
            }
        }

        if (await repository.CommitAsync(submission, request, previous, cancellationToken))
            return request;

        var committed = await repository.FindSubmissionAsync(userId, operationId, cancellationToken);
        if (committed?.Result is not null)
            return Replay(committed, fingerprint);
        await repository.AbandonAsync(userId, submission, cancellationToken);
        throw new RentalConfirmationException(409, "stale_version");
    }

    public async Task<StoredRentalConfirmation> FindAsync(Guid userId, Guid requestId, CancellationToken cancellationToken) =>
        await repository.FindAsync(userId, requestId, cancellationToken)
        ?? throw new RentalConfirmationException(404, "request_not_found");

    public async Task<RentalConfirmationRequest?> FindSubmissionResultAsync(
        Guid userId, Guid? requestId, Guid key, CancellationToken cancellationToken) =>
        (await repository.FindSubmissionAsync(userId, OperationId(userId, requestId, key), cancellationToken))?.Result;

    public Task<RentalConfirmationRequest?> CloseSubmissionAsync(
        Guid userId, Guid? requestId, Guid key, CancellationToken cancellationToken) =>
        repository.CloseSubmissionAsync(userId, OperationId(userId, requestId, key), cancellationToken);

    private static string OperationId(Guid userId, Guid? requestId, Guid key) => requestId.HasValue
        ? $"resubmit:{userId:N}:{requestId:N}:{key:N}"
        : $"submit:{userId:N}:{key:N}";

    public async Task<(Stream Content, string MediaType)> OpenContractAsync(
        Guid userId, Guid requestId, CancellationToken cancellationToken)
    {
        var request = (await FindAsync(userId, requestId, cancellationToken)).Request;
        return (await storage.OpenAsync(request.Contract.BlobKey, cancellationToken), request.Contract.MediaType);
    }

    public async Task<RentalConfirmationPage> ListAsync(
        Guid userId, int limit, string? cursor, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
            throw new RentalConfirmationException(400, "invalid_limit", "limit");
        var (beforeCreatedAt, beforeId) = DecodeCursor(userId, cursor);
        var items = await repository.ListAsync(userId, beforeCreatedAt, beforeId, limit + 1, cancellationToken);
        if (items.Count <= limit)
            return new(items, null);

        var last = items[limit - 1];
        var nextCursor = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{userId:N}:{last.CreatedAt.UtcTicks}:{last.RequestId:N}")));
        return new(items.Take(limit).ToArray(), nextCursor);
    }

    private static (long?, string?) DecodeCursor(Guid userId, string? cursor)
    {
        if (cursor is null)
            return (null, null);
        Span<byte> bytes = stackalloc byte[96];
        if (Convert.TryFromBase64String(cursor, bytes, out var count))
        {
            var parts = Encoding.UTF8.GetString(bytes[..count]).Split(':');
            if (parts.Length == 3 && parts[0] == userId.ToString("N") &&
                long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
                Guid.TryParseExact(parts[2], "N", out var id))
                return (ticks, id.ToString("N"));
        }

        throw new RentalConfirmationException(400, "invalid_cursor", "cursor");
    }

    private static RentalConfirmationRequest? ReplayIfClaimed(RentalSubmission? submission, string fingerprint)
    {
        if (submission is null)
            return null;
        if (submission.Fingerprint.Length == 0)
            throw new RentalConfirmationException(409, "submission_closed");
        if (submission.Fingerprint != fingerprint)
            throw new RentalConfirmationException(409, "idempotency_key_reused");

        return submission.CanRetry ? null : Replay(submission, fingerprint);
    }

    private static RentalConfirmationRequest Replay(RentalSubmission submission, string fingerprint)
    {
        if (submission.Fingerprint != fingerprint)
            throw new RentalConfirmationException(409, "idempotency_key_reused");
        return submission.Result ?? throw new RentalConfirmationException(409, "submission_in_progress");
    }
}
