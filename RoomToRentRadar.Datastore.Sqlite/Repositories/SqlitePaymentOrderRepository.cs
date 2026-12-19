using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence and least-privilege read projections for the <see cref="PaymentOrder"/> aggregate
/// (<c>docs/erd.md</c> §4.24–4.25, ADR-016, US15/BR-PAY-02..15). Commands join the ambient
/// <see cref="SqliteAmbientTransaction"/> when a unit of work is active; unique payment indexes are the
/// final concurrency backstop and are translated into stable <see cref="PaymentConflictException"/> codes.
/// </summary>
public sealed class SqlitePaymentOrderRepository : IPaymentOrderRepository
{
    private const int SqliteConstraintErrorCode = 19;
    private const int DefaultMaxPageSize = 50;
    private const int AttemptColumnOffset = 23;

    private const string OrderSelectColumns = """
        o.Id, o.PayerUserId, o.RoomId, o.PurposeType, o.AmountVnd, o.Currency, o.Provider, o.Status,
        o.IdempotencyKey, o.RequestFingerprint, o.AttemptCount, o.ExpiresAtUtc, o.SucceededAtUtc,
        o.CancelledAtUtc, o.ExpiredAtUtc, o.FailedAtUtc, o.ReviewReasonCode, o.ReviewedByUserId,
        o.ReviewedAtUtc, o.ReviewResolutionNote, o.CreatedAtUtc, o.UpdatedAtUtc, o.Version
        """;

    private const string AttemptSelectColumns = """
        a.Id, a.PaymentOrderId, a.AttemptNumber, a.Provider, a.ProviderOrderRef, a.ProviderInternalOrderId,
        a.ProviderTransactionRef, a.Status, a.LaunchTokenHash, a.LaunchTokenExpiresAtUtc, a.LaunchedAtUtc,
        a.CompletedAtUtc, a.FailureCode, a.CreatedAtUtc
        """;

    private const string InsertAttemptSql = """
        INSERT INTO PaymentAttempts (
            Id, PaymentOrderId, AttemptNumber, Provider, ProviderOrderRef, ProviderInternalOrderId,
            ProviderTransactionRef, Status, LaunchTokenHash, LaunchTokenExpiresAtUtc, LaunchedAtUtc,
            CompletedAtUtc, FailureCode, CreatedAtUtc
        ) VALUES (
            @id, @paymentOrderId, @attemptNumber, @provider, @providerOrderRef, @providerInternalOrderId,
            @providerTransactionRef, @status, @launchTokenHash, @launchTokenExpiresAtUtc, @launchedAtUtc,
            @completedAtUtc, @failureCode, @createdAtUtc
        );
        """;

    private const string UpsertAttemptSql = """
        INSERT INTO PaymentAttempts (
            Id, PaymentOrderId, AttemptNumber, Provider, ProviderOrderRef, ProviderInternalOrderId,
            ProviderTransactionRef, Status, LaunchTokenHash, LaunchTokenExpiresAtUtc, LaunchedAtUtc,
            CompletedAtUtc, FailureCode, CreatedAtUtc
        ) VALUES (
            @id, @paymentOrderId, @attemptNumber, @provider, @providerOrderRef, @providerInternalOrderId,
            @providerTransactionRef, @status, @launchTokenHash, @launchTokenExpiresAtUtc, @launchedAtUtc,
            @completedAtUtc, @failureCode, @createdAtUtc
        )
        ON CONFLICT(Id) DO UPDATE SET
            ProviderInternalOrderId = excluded.ProviderInternalOrderId,
            ProviderTransactionRef = excluded.ProviderTransactionRef,
            Status = excluded.Status,
            LaunchedAtUtc = excluded.LaunchedAtUtc,
            CompletedAtUtc = excluded.CompletedAtUtc,
            FailureCode = excluded.FailureCode;
        """;

    private readonly SqliteDbContext _dbContext;

    public SqlitePaymentOrderRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    // ------------------------------------------------------------------ aggregate lookups

    public async Task<PaymentOrder?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            "WHERE o.Id = @id",
            cmd => cmd.Parameters.AddWithValue("@id", id),
            ct).ConfigureAwait(false);
    }

    /// <summary>Anti-IDOR (GUARDRAILS §1.5.6): another payer's order behaves exactly like a missing one.</summary>
    public async Task<PaymentOrder?> GetOwnedByIdAsync(string id, string payerUserId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(payerUserId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            "WHERE o.Id = @id AND o.PayerUserId = @payerUserId",
            cmd =>
            {
                cmd.Parameters.AddWithValue("@id", id);
                cmd.Parameters.AddWithValue("@payerUserId", payerUserId);
            },
            ct).ConfigureAwait(false);
    }

    public async Task<PaymentOrder?> GetByIdempotencyAsync(
        string payerUserId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payerUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            "WHERE o.PayerUserId = @payerUserId AND o.IdempotencyKey = @idempotencyKey",
            cmd =>
            {
                cmd.Parameters.AddWithValue("@payerUserId", payerUserId);
                cmd.Parameters.AddWithValue("@idempotencyKey", idempotencyKey);
            },
            ct).ConfigureAwait(false);
    }

    public async Task<PaymentOrder?> GetByLaunchTokenHashAsync(string launchTokenHash, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launchTokenHash);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            "WHERE o.Id = (SELECT PaymentOrderId FROM PaymentAttempts WHERE LaunchTokenHash = @launchTokenHash LIMIT 1)",
            cmd => cmd.Parameters.AddWithValue("@launchTokenHash", launchTokenHash),
            ct).ConfigureAwait(false);
    }

    public async Task<PaymentOrder?> GetByProviderOrderRefAsync(string providerOrderRef, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerOrderRef);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            "WHERE o.Id = (SELECT PaymentOrderId FROM PaymentAttempts WHERE ProviderOrderRef = @providerOrderRef LIMIT 1)",
            cmd => cmd.Parameters.AddWithValue("@providerOrderRef", providerOrderRef),
            ct).ConfigureAwait(false);
    }

    public async Task<PaymentOrder?> GetByProviderTransactionRefAsync(
        string providerTransactionRef,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerTransactionRef);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        return await ReadOrderAsync(
            lease,
            """
            WHERE o.Id = (
                SELECT PaymentOrderId FROM PaymentAttempts
                WHERE ProviderTransactionRef = @providerTransactionRef
                ORDER BY PaymentOrderId ASC
                LIMIT 1)
            """,
            cmd => cmd.Parameters.AddWithValue("@providerTransactionRef", providerTransactionRef),
            ct).ConfigureAwait(false);
    }

    public async Task<bool> HasActiveOrderForRoomAsync(
        string roomId,
        string? excludePaymentOrderId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        var excludeClause = string.IsNullOrWhiteSpace(excludePaymentOrderId)
            ? string.Empty
            : " AND o.Id <> @excludePaymentOrderId";
        cmd.CommandText = $"""
            SELECT COUNT(1)
            FROM PaymentOrders o
            WHERE o.RoomId = @roomId
              AND o.Status IN (@createdStatus, @pendingStatus){excludeClause};
            """;
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@createdStatus", PaymentOrderStatus.Created.ToString());
        cmd.Parameters.AddWithValue("@pendingStatus", PaymentOrderStatus.Pending.ToString());
        if (!string.IsNullOrWhiteSpace(excludePaymentOrderId))
        {
            cmd.Parameters.AddWithValue("@excludePaymentOrderId", excludePaymentOrderId);
        }

        return await CountIsPositiveAsync(cmd, ct).ConfigureAwait(false);
    }

    public async Task<bool> HasActiveOrderForPayerAsync(string payerUserId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payerUserId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(1)
            FROM PaymentOrders o
            WHERE o.PayerUserId = @payerUserId
              AND o.Status IN (@createdStatus, @pendingStatus);
            """;
        cmd.Parameters.AddWithValue("@payerUserId", payerUserId);
        cmd.Parameters.AddWithValue("@createdStatus", PaymentOrderStatus.Created.ToString());
        cmd.Parameters.AddWithValue("@pendingStatus", PaymentOrderStatus.Pending.ToString());

        return await CountIsPositiveAsync(cmd, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ writes

    public async Task AddAsync(PaymentOrder order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using SqliteTransaction? localTransaction = lease.Transaction is null ? lease.Connection.BeginTransaction() : null;

        await using (var cmd = CreateCommandWithTransaction(lease, localTransaction))
        {
            cmd.CommandText = """
                INSERT INTO PaymentOrders (
                    Id, PayerUserId, RoomId, PurposeType, AmountVnd, Currency, Provider, Status,
                    IdempotencyKey, RequestFingerprint, AttemptCount, ExpiresAtUtc, SucceededAtUtc,
                    CancelledAtUtc, ExpiredAtUtc, FailedAtUtc, ReviewReasonCode, ReviewedByUserId,
                    ReviewedAtUtc, ReviewResolutionNote, CreatedAtUtc, UpdatedAtUtc, Version
                ) VALUES (
                    @id, @payerUserId, @roomId, @purposeType, @amountVnd, @currency, @provider, @status,
                    @idempotencyKey, @requestFingerprint, @attemptCount, @expiresAtUtc, @succeededAtUtc,
                    @cancelledAtUtc, @expiredAtUtc, @failedAtUtc, @reviewReasonCode, @reviewedByUserId,
                    @reviewedAtUtc, @reviewResolutionNote, @createdAtUtc, @updatedAtUtc, @version
                );
                """;
            BindOrderParameters(cmd, order);
            await ExecuteWriteAsync(cmd, ct).ConfigureAwait(false);
        }

        foreach (var attempt in order.Attempts)
        {
            await ExecuteAttemptWriteAsync(lease, localTransaction, InsertAttemptSql, attempt, ct).ConfigureAwait(false);
        }

        localTransaction?.Commit();
        order.MarkPersisted();
    }

    /// <summary>
    /// Optimistic concurrency (GUARDRAILS §1.5.2) against <see cref="PaymentOrder.LoadedVersion"/>.
    /// Owned attempts are upserted by Id and never deleted so attempt history is retained (BR-PAY-15).
    /// </summary>
    public async Task UpdateAsync(PaymentOrder order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        var expectedVersion = order.LoadedVersion;

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using SqliteTransaction? localTransaction = lease.Transaction is null ? lease.Connection.BeginTransaction() : null;

        await using (var cmd = CreateCommandWithTransaction(lease, localTransaction))
        {
            cmd.CommandText = """
                UPDATE PaymentOrders SET
                    Status = @status,
                    AttemptCount = @attemptCount,
                    ExpiresAtUtc = @expiresAtUtc,
                    SucceededAtUtc = @succeededAtUtc,
                    CancelledAtUtc = @cancelledAtUtc,
                    ExpiredAtUtc = @expiredAtUtc,
                    FailedAtUtc = @failedAtUtc,
                    ReviewReasonCode = @reviewReasonCode,
                    ReviewedByUserId = @reviewedByUserId,
                    ReviewedAtUtc = @reviewedAtUtc,
                    ReviewResolutionNote = @reviewResolutionNote,
                    UpdatedAtUtc = @updatedAtUtc,
                    Version = @version
                WHERE Id = @id AND Version = @expectedVersion;
                """;
            BindOrderUpdateParameters(cmd, order, expectedVersion);

            var rowsAffected = await ExecuteWriteAsync(cmd, ct).ConfigureAwait(false);
            if (rowsAffected == 0)
            {
                throw new ConcurrencyConflictException(
                    $"Optimistic concurrency conflict occurred updating payment order '{order.Id}' (expected version {expectedVersion}).");
            }
        }

        foreach (var attempt in order.Attempts)
        {
            await ExecuteAttemptWriteAsync(lease, localTransaction, UpsertAttemptSql, attempt, ct).ConfigureAwait(false);
        }

        localTransaction?.Commit();
        order.MarkPersisted();
    }

    /// <summary>
    /// Updates only the attempt row (launch/failure/status fields) without rewriting the order row or its
    /// <c>Version</c> (attempt-level terminal failure keeps the order and hold unchanged, BR-PAY-07).
    /// </summary>
    public async Task UpdateAttemptOnlyAsync(
        string paymentOrderId,
        PaymentAttempt attempt,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);
        ArgumentNullException.ThrowIfNull(attempt);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE PaymentAttempts SET
                ProviderInternalOrderId = @providerInternalOrderId,
                ProviderTransactionRef = @providerTransactionRef,
                Status = @status,
                LaunchedAtUtc = @launchedAtUtc,
                CompletedAtUtc = @completedAtUtc,
                FailureCode = @failureCode
            WHERE Id = @id AND PaymentOrderId = @paymentOrderId;
            """;
        cmd.Parameters.AddWithValue("@id", attempt.Id);
        cmd.Parameters.AddWithValue("@paymentOrderId", paymentOrderId);
        cmd.Parameters.AddWithValue("@providerInternalOrderId", (object?)attempt.ProviderInternalOrderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerTransactionRef", (object?)attempt.ProviderTransactionRef ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", attempt.Status.ToString());
        cmd.Parameters.AddWithValue("@launchedAtUtc", FormatNullableUtc(attempt.LaunchedAtUtc));
        cmd.Parameters.AddWithValue("@completedAtUtc", FormatNullableUtc(attempt.CompletedAtUtc));
        cmd.Parameters.AddWithValue("@failureCode", (object?)attempt.FailureCode ?? DBNull.Value);

        var rowsAffected = await ExecuteWriteAsync(cmd, ct).ConfigureAwait(false);
        if (rowsAffected == 0)
        {
            throw new ConcurrencyConflictException(
                $"Optimistic concurrency conflict occurred updating payment attempt '{attempt.Id}' for payment order '{paymentOrderId}'.");
        }
    }

    // ------------------------------------------------------------------ paged projections

    public async Task<PagedResult<PaymentOrderSummaryDto>> ListByPayerAsync(
        string payerUserId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payerUserId);
        var (effectivePageNumber, effectivePageSize, offset) = NormalizePaging(pageNumber, pageSize);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await CountAsync(
            lease,
            "SELECT COUNT(1) FROM PaymentOrders WHERE PayerUserId = @payerUserId;",
            cmd => cmd.Parameters.AddWithValue("@payerUserId", payerUserId),
            ct).ConfigureAwait(false);

        var items = totalCount == 0
            ? new List<PaymentOrderSummaryDto>()
            : await QueryAsync(
                lease,
                """
                SELECT Id, RoomId, PurposeType, AmountVnd, Currency, Provider, Status,
                       CreatedAtUtc, ExpiresAtUtc, SucceededAtUtc
                FROM PaymentOrders
                WHERE PayerUserId = @payerUserId
                ORDER BY CreatedAtUtc DESC, Id DESC
                LIMIT @limit OFFSET @offset;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("@payerUserId", payerUserId);
                    cmd.Parameters.AddWithValue("@limit", effectivePageSize);
                    cmd.Parameters.AddWithValue("@offset", offset);
                },
                ReadPayerSummary,
                ct).ConfigureAwait(false);

        return new PagedResult<PaymentOrderSummaryDto>(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordReceiptsAsync(
        string landlordUserId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(landlordUserId);
        var (effectivePageNumber, effectivePageSize, offset) = NormalizePaging(pageNumber, pageSize);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await CountAsync(
            lease,
            """
            SELECT COUNT(1)
            FROM PaymentOrders o
            INNER JOIN Rooms r ON r.Id = o.RoomId
            WHERE r.LandlordId = @landlordUserId AND o.Status = @succeededStatus;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("@landlordUserId", landlordUserId);
                cmd.Parameters.AddWithValue("@succeededStatus", PaymentOrderStatus.Succeeded.ToString());
            },
            ct).ConfigureAwait(false);

        var items = totalCount == 0
            ? new List<LandlordDepositReceiptDto>()
            : await QueryAsync(
                lease,
                """
                SELECT o.Id, o.RoomId, r.Title, o.AmountVnd, o.Currency, o.SucceededAtUtc
                FROM PaymentOrders o
                INNER JOIN Rooms r ON r.Id = o.RoomId
                WHERE r.LandlordId = @landlordUserId AND o.Status = @succeededStatus
                ORDER BY o.SucceededAtUtc DESC, o.Id DESC
                LIMIT @limit OFFSET @offset;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("@landlordUserId", landlordUserId);
                    cmd.Parameters.AddWithValue("@succeededStatus", PaymentOrderStatus.Succeeded.ToString());
                    cmd.Parameters.AddWithValue("@limit", effectivePageSize);
                    cmd.Parameters.AddWithValue("@offset", offset);
                },
                ReadLandlordReceipt,
                ct).ConfigureAwait(false);

        return new PagedResult<LandlordDepositReceiptDto>(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<PagedResult<AdminPaymentOrderSummaryDto>> ListAdminAsync(
        PaymentOrderStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            // GUARDRAILS 1.5.1 whitelist: a casted number must never reach a query.
            throw new DomainValidationException($"Payment order status '{(int)status.Value}' is not a recognized status.");
        }

        var (effectivePageNumber, effectivePageSize, offset) = NormalizePaging(pageNumber, pageSize);
        var statusClause = status.HasValue ? " WHERE Status = @status" : string.Empty;
        Action<SqliteCommand> bindFilter = cmd =>
        {
            if (status.HasValue)
            {
                cmd.Parameters.AddWithValue("@status", status.Value.ToString());
            }
        };

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await CountAsync(
            lease,
            $"SELECT COUNT(1) FROM PaymentOrders{statusClause};",
            bindFilter,
            ct).ConfigureAwait(false);

        var items = totalCount == 0
            ? new List<AdminPaymentOrderSummaryDto>()
            : await QueryAsync(
                lease,
                $"""
                SELECT Id, PayerUserId, RoomId, PurposeType, AmountVnd, Currency, Provider, Status,
                       AttemptCount, CreatedAtUtc, ExpiresAtUtc, SucceededAtUtc, ReviewReasonCode
                FROM PaymentOrders{statusClause}
                ORDER BY CreatedAtUtc DESC, Id DESC
                LIMIT @limit OFFSET @offset;
                """,
                cmd =>
                {
                    bindFilter(cmd);
                    cmd.Parameters.AddWithValue("@limit", effectivePageSize);
                    cmd.Parameters.AddWithValue("@offset", offset);
                },
                ReadAdminSummary,
                ct).ConfigureAwait(false);

        return new PagedResult<AdminPaymentOrderSummaryDto>(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<IReadOnlyList<PaymentOrder>> ListActiveAsync(int maxCount, CancellationToken ct = default)
    {
        var effectiveMaxCount = Math.Max(maxCount, 0);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var rows = new List<OrderRow>();
        var attemptsByOrderId = new Dictionary<string, List<PaymentAttempt>>(StringComparer.Ordinal);
        await using (var cmd = lease.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT {OrderSelectColumns}, {AttemptSelectColumns}
                FROM (
                    SELECT * FROM PaymentOrders o
                    WHERE o.Status IN (@createdStatus, @pendingStatus)
                    ORDER BY o.ExpiresAtUtc ASC, o.Id ASC
                    LIMIT @maxCount
                ) o
                LEFT JOIN PaymentAttempts a ON a.PaymentOrderId = o.Id
                ORDER BY o.ExpiresAtUtc ASC, o.Id ASC, a.AttemptNumber ASC;
                """;
            cmd.Parameters.AddWithValue("@createdStatus", PaymentOrderStatus.Created.ToString());
            cmd.Parameters.AddWithValue("@pendingStatus", PaymentOrderStatus.Pending.ToString());
            cmd.Parameters.AddWithValue("@maxCount", effectiveMaxCount);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var orderRow = ReadOrderRow(reader);
                if (rows.Count == 0 || !string.Equals(rows[^1].Id, orderRow.Id, StringComparison.Ordinal))
                {
                    rows.Add(orderRow);
                    attemptsByOrderId[orderRow.Id] = new List<PaymentAttempt>();
                }

                if (!reader.IsDBNull(AttemptColumnOffset))
                {
                    attemptsByOrderId[orderRow.Id].Add(ReadAttempt(reader, AttemptColumnOffset));
                }
            }
        }

        var orders = new List<PaymentOrder>(rows.Count);
        foreach (var row in rows)
        {
            orders.Add(RehydrateOrder(row, attemptsByOrderId[row.Id]));
        }

        return orders;
    }

    // ------------------------------------------------------------------ load + map

    private static async Task<PaymentOrder?> ReadOrderAsync(
        SqliteConnectionLease lease,
        string whereClause,
        Action<SqliteCommand> bindFilter,
        CancellationToken ct)
    {
        OrderRow orderRow;
        await using (var cmd = lease.CreateCommand())
        {
            cmd.CommandText = $"SELECT {OrderSelectColumns} FROM PaymentOrders o {whereClause} LIMIT 1;";
            bindFilter(cmd);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            orderRow = ReadOrderRow(reader);
        }

        var attempts = await QueryAsync(
            lease,
            $"SELECT {AttemptSelectColumns} FROM PaymentAttempts a WHERE a.PaymentOrderId = @paymentOrderId ORDER BY a.AttemptNumber ASC;",
            cmd => cmd.Parameters.AddWithValue("@paymentOrderId", orderRow.Id),
            reader => ReadAttempt(reader, offset: 0),
            ct).ConfigureAwait(false);

        return RehydrateOrder(orderRow, attempts);
    }

    private sealed record OrderRow(
        string Id,
        string PayerUserId,
        string RoomId,
        PaymentPurposeType PurposeType,
        long AmountVnd,
        PaymentCurrency Currency,
        PaymentProvider Provider,
        PaymentOrderStatus Status,
        string IdempotencyKey,
        string RequestFingerprint,
        int AttemptCount,
        DateTime ExpiresAtUtc,
        DateTime? SucceededAtUtc,
        DateTime? CancelledAtUtc,
        DateTime? ExpiredAtUtc,
        DateTime? FailedAtUtc,
        PaymentReviewReasonCode? ReviewReasonCode,
        string? ReviewedByUserId,
        DateTime? ReviewedAtUtc,
        string? ReviewResolutionNote,
        DateTime CreatedAtUtc,
        DateTime UpdatedAtUtc,
        int Version);

    private static OrderRow ReadOrderRow(SqliteDataReader reader) => new(
        Id: reader.GetString(0),
        PayerUserId: reader.GetString(1),
        RoomId: reader.GetString(2),
        PurposeType: ParseEnum<PaymentPurposeType>(reader.GetString(3)),
        AmountVnd: reader.GetInt64(4),
        Currency: ParseEnum<PaymentCurrency>(reader.GetString(5)),
        Provider: ParseEnum<PaymentProvider>(reader.GetString(6)),
        Status: ParseEnum<PaymentOrderStatus>(reader.GetString(7)),
        IdempotencyKey: reader.GetString(8),
        RequestFingerprint: reader.GetString(9),
        AttemptCount: reader.GetInt32(10),
        ExpiresAtUtc: ParseUtc(reader.GetString(11)),
        SucceededAtUtc: GetNullableUtc(reader, 12),
        CancelledAtUtc: GetNullableUtc(reader, 13),
        ExpiredAtUtc: GetNullableUtc(reader, 14),
        FailedAtUtc: GetNullableUtc(reader, 15),
        ReviewReasonCode: reader.IsDBNull(16) ? null : ParseEnum<PaymentReviewReasonCode>(reader.GetString(16)),
        ReviewedByUserId: GetNullableString(reader, 17),
        ReviewedAtUtc: GetNullableUtc(reader, 18),
        ReviewResolutionNote: GetNullableString(reader, 19),
        CreatedAtUtc: ParseUtc(reader.GetString(20)),
        UpdatedAtUtc: ParseUtc(reader.GetString(21)),
        Version: reader.GetInt32(22));

    private static PaymentAttempt ReadAttempt(SqliteDataReader reader, int offset) => PaymentAttempt.Rehydrate(
        id: reader.GetString(offset),
        paymentOrderId: reader.GetString(offset + 1),
        attemptNumber: reader.GetInt32(offset + 2),
        provider: ParseEnum<PaymentProvider>(reader.GetString(offset + 3)),
        providerOrderRef: reader.GetString(offset + 4),
        providerInternalOrderId: GetNullableString(reader, offset + 5),
        providerTransactionRef: GetNullableString(reader, offset + 6),
        status: ParseEnum<PaymentAttemptStatus>(reader.GetString(offset + 7)),
        launchTokenHash: GetNullableString(reader, offset + 8),
        launchTokenExpiresAtUtc: GetNullableUtc(reader, offset + 9),
        launchedAtUtc: GetNullableUtc(reader, offset + 10),
        completedAtUtc: GetNullableUtc(reader, offset + 11),
        failureCode: GetNullableString(reader, offset + 12),
        createdAtUtc: ParseUtc(reader.GetString(offset + 13)));

    private static PaymentOrder RehydrateOrder(OrderRow row, IReadOnlyList<PaymentAttempt> attempts) =>
        PaymentOrder.Rehydrate(
            id: row.Id,
            payerUserId: row.PayerUserId,
            roomId: row.RoomId,
            purposeType: row.PurposeType,
            amountVnd: row.AmountVnd,
            currency: row.Currency,
            provider: row.Provider,
            status: row.Status,
            idempotencyKey: row.IdempotencyKey,
            requestFingerprint: row.RequestFingerprint,
            attemptCount: row.AttemptCount,
            expiresAtUtc: row.ExpiresAtUtc,
            succeededAtUtc: row.SucceededAtUtc,
            cancelledAtUtc: row.CancelledAtUtc,
            expiredAtUtc: row.ExpiredAtUtc,
            failedAtUtc: row.FailedAtUtc,
            reviewReasonCode: row.ReviewReasonCode,
            reviewedByUserId: row.ReviewedByUserId,
            reviewedAtUtc: row.ReviewedAtUtc,
            reviewResolutionNote: row.ReviewResolutionNote,
            createdAtUtc: row.CreatedAtUtc,
            updatedAtUtc: row.UpdatedAtUtc,
            version: row.Version,
            attempts: attempts);

    private static PaymentOrderSummaryDto ReadPayerSummary(SqliteDataReader reader) => new(
        PaymentOrderId: reader.GetString(0),
        RoomId: reader.GetString(1),
        PurposeType: ParseEnum<PaymentPurposeType>(reader.GetString(2)),
        AmountVnd: reader.GetInt64(3),
        Currency: ParseEnum<PaymentCurrency>(reader.GetString(4)),
        Provider: ParseEnum<PaymentProvider>(reader.GetString(5)),
        Status: ParseEnum<PaymentOrderStatus>(reader.GetString(6)),
        CreatedAtUtc: ParseUtc(reader.GetString(7)),
        ExpiresAtUtc: ParseUtc(reader.GetString(8)),
        SucceededAtUtc: GetNullableUtc(reader, 9));

    private static LandlordDepositReceiptDto ReadLandlordReceipt(SqliteDataReader reader) => new(
        PaymentOrderId: reader.GetString(0),
        RoomId: reader.GetString(1),
        RoomTitle: reader.GetString(2),
        AmountVnd: reader.GetInt64(3),
        Currency: ParseEnum<PaymentCurrency>(reader.GetString(4)),
        SucceededAtUtc: ParseUtc(reader.GetString(5)));

    private static AdminPaymentOrderSummaryDto ReadAdminSummary(SqliteDataReader reader) => new(
        PaymentOrderId: reader.GetString(0),
        PayerUserId: reader.GetString(1),
        RoomId: reader.GetString(2),
        PurposeType: ParseEnum<PaymentPurposeType>(reader.GetString(3)),
        AmountVnd: reader.GetInt64(4),
        Currency: ParseEnum<PaymentCurrency>(reader.GetString(5)),
        Provider: ParseEnum<PaymentProvider>(reader.GetString(6)),
        Status: ParseEnum<PaymentOrderStatus>(reader.GetString(7)),
        AttemptCount: reader.GetInt32(8),
        CreatedAtUtc: ParseUtc(reader.GetString(9)),
        ExpiresAtUtc: ParseUtc(reader.GetString(10)),
        SucceededAtUtc: GetNullableUtc(reader, 11),
        ReviewReasonCode: reader.IsDBNull(12) ? null : ParseEnum<PaymentReviewReasonCode>(reader.GetString(12)));

    // ------------------------------------------------------------------ parameter binding

    private static void BindOrderParameters(SqliteCommand cmd, PaymentOrder order)
    {
        cmd.Parameters.AddWithValue("@id", order.Id);
        cmd.Parameters.AddWithValue("@payerUserId", order.PayerUserId);
        cmd.Parameters.AddWithValue("@roomId", order.RoomId);
        cmd.Parameters.AddWithValue("@purposeType", order.PurposeType.ToString());
        cmd.Parameters.AddWithValue("@amountVnd", order.AmountVnd);
        cmd.Parameters.AddWithValue("@currency", order.Currency.ToString());
        cmd.Parameters.AddWithValue("@provider", order.Provider.ToString());
        cmd.Parameters.AddWithValue("@status", order.Status.ToString());
        cmd.Parameters.AddWithValue("@idempotencyKey", order.IdempotencyKey);
        cmd.Parameters.AddWithValue("@requestFingerprint", order.RequestFingerprint);
        cmd.Parameters.AddWithValue("@attemptCount", order.AttemptCount);
        cmd.Parameters.AddWithValue("@expiresAtUtc", FormatUtc(order.ExpiresAtUtc));
        cmd.Parameters.AddWithValue("@succeededAtUtc", FormatNullableUtc(order.SucceededAtUtc));
        cmd.Parameters.AddWithValue("@cancelledAtUtc", FormatNullableUtc(order.CancelledAtUtc));
        cmd.Parameters.AddWithValue("@expiredAtUtc", FormatNullableUtc(order.ExpiredAtUtc));
        cmd.Parameters.AddWithValue("@failedAtUtc", FormatNullableUtc(order.FailedAtUtc));
        cmd.Parameters.AddWithValue("@reviewReasonCode", (object?)order.ReviewReasonCode?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reviewedByUserId", (object?)order.ReviewedByUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reviewedAtUtc", FormatNullableUtc(order.ReviewedAtUtc));
        cmd.Parameters.AddWithValue("@reviewResolutionNote", (object?)order.ReviewResolutionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(order.CreatedAtUtc));
        cmd.Parameters.AddWithValue("@updatedAtUtc", FormatUtc(order.UpdatedAtUtc));
        cmd.Parameters.AddWithValue("@version", order.Version);
    }

    private static void BindOrderUpdateParameters(SqliteCommand cmd, PaymentOrder order, int expectedVersion)
    {
        cmd.Parameters.AddWithValue("@id", order.Id);
        cmd.Parameters.AddWithValue("@status", order.Status.ToString());
        cmd.Parameters.AddWithValue("@attemptCount", order.AttemptCount);
        cmd.Parameters.AddWithValue("@expiresAtUtc", FormatUtc(order.ExpiresAtUtc));
        cmd.Parameters.AddWithValue("@succeededAtUtc", FormatNullableUtc(order.SucceededAtUtc));
        cmd.Parameters.AddWithValue("@cancelledAtUtc", FormatNullableUtc(order.CancelledAtUtc));
        cmd.Parameters.AddWithValue("@expiredAtUtc", FormatNullableUtc(order.ExpiredAtUtc));
        cmd.Parameters.AddWithValue("@failedAtUtc", FormatNullableUtc(order.FailedAtUtc));
        cmd.Parameters.AddWithValue("@reviewReasonCode", (object?)order.ReviewReasonCode?.ToString() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reviewedByUserId", (object?)order.ReviewedByUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reviewedAtUtc", FormatNullableUtc(order.ReviewedAtUtc));
        cmd.Parameters.AddWithValue("@reviewResolutionNote", (object?)order.ReviewResolutionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@updatedAtUtc", FormatUtc(order.UpdatedAtUtc));
        cmd.Parameters.AddWithValue("@version", order.Version);
        cmd.Parameters.AddWithValue("@expectedVersion", expectedVersion);
    }

    private static void BindAttemptParameters(SqliteCommand cmd, PaymentAttempt attempt)
    {
        cmd.Parameters.AddWithValue("@id", attempt.Id);
        cmd.Parameters.AddWithValue("@paymentOrderId", attempt.PaymentOrderId);
        cmd.Parameters.AddWithValue("@attemptNumber", attempt.AttemptNumber);
        cmd.Parameters.AddWithValue("@provider", attempt.Provider.ToString());
        cmd.Parameters.AddWithValue("@providerOrderRef", attempt.ProviderOrderRef);
        cmd.Parameters.AddWithValue("@providerInternalOrderId", (object?)attempt.ProviderInternalOrderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerTransactionRef", (object?)attempt.ProviderTransactionRef ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", attempt.Status.ToString());
        cmd.Parameters.AddWithValue("@launchTokenHash", (object?)attempt.LaunchTokenHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@launchTokenExpiresAtUtc", FormatNullableUtc(attempt.LaunchTokenExpiresAtUtc));
        cmd.Parameters.AddWithValue("@launchedAtUtc", FormatNullableUtc(attempt.LaunchedAtUtc));
        cmd.Parameters.AddWithValue("@completedAtUtc", FormatNullableUtc(attempt.CompletedAtUtc));
        cmd.Parameters.AddWithValue("@failureCode", (object?)attempt.FailureCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(attempt.CreatedAtUtc));
    }

    // ------------------------------------------------------------------ command helpers + constraint translation

    private static async Task ExecuteAttemptWriteAsync(
        SqliteConnectionLease lease,
        SqliteTransaction? localTransaction,
        string sql,
        PaymentAttempt attempt,
        CancellationToken ct)
    {
        await using var cmd = CreateCommandWithTransaction(lease, localTransaction);
        cmd.CommandText = sql;
        BindAttemptParameters(cmd, attempt);
        await ExecuteWriteAsync(cmd, ct).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteWriteAsync(SqliteCommand cmd, CancellationToken ct)
    {
        try
        {
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            var conflict = MapPaymentConstraintViolation(ex);
            if (conflict is not null)
            {
                throw conflict;
            }

            throw;
        }
    }

    /// <summary>
    /// SQLite reports unique-index violations as <c>UNIQUE constraint failed: Table.Column...</c> (or the index
    /// name), so both forms are matched. Any other error (FK, CHECK, PK, NOT NULL) returns null and propagates.
    /// </summary>
    private static PaymentConflictException? MapPaymentConstraintViolation(SqliteException ex)
    {
        if (ex.SqliteErrorCode != SqliteConstraintErrorCode ||
            !ex.Message.Contains("UNIQUE constraint failed", StringComparison.Ordinal))
        {
            return null;
        }

        var message = ex.Message;
        if (Mentions(message, "UX_PaymentAttempts_Order_Attempt", "PaymentAttempts.PaymentOrderId", "PaymentAttempts.AttemptNumber"))
        {
            return new PaymentConflictException(
                "Payment attempt uniqueness conflict (attempt number already exists for this order).",
                ProblemCodes.PaymentAttemptLimitReached);
        }

        if (Mentions(
                message,
                "UX_PaymentAttempts_Provider_OrderRef",
                "PaymentAttempts.ProviderOrderRef",
                "UX_PaymentAttempts_Provider_TransactionRef",
                "PaymentAttempts.ProviderTransactionRef",
                "UX_PaymentAttempts_LaunchTokenHash",
                "PaymentAttempts.LaunchTokenHash"))
        {
            return new PaymentConflictException(
                "Payment attempt uniqueness conflict (provider reference or launch token already exists).",
                ProblemCodes.PaymentInvalidState);
        }

        if (Mentions(message, "UX_PaymentOrders_Payer_IdempotencyKey", "PaymentOrders.IdempotencyKey"))
        {
            return new PaymentConflictException(
                "A payment order with the same payer and idempotency key already exists.",
                ProblemCodes.PaymentIdempotencyConflict);
        }

        if (Mentions(message, "UX_PaymentOrders_ActiveRoomHold", "PaymentOrders.RoomId"))
        {
            return new PaymentConflictException(
                "Another active payment order already holds this room.",
                ProblemCodes.RoomDepositInProgress);
        }

        if (Mentions(message, "UX_PaymentOrders_ActivePayerHold", "PaymentOrders.PayerUserId"))
        {
            return new PaymentConflictException(
                "The payer already has an active payment order.",
                ProblemCodes.ActivePaymentOrderExists);
        }

        return null;
    }

    private static bool Mentions(string message, params string[] fragments) =>
        fragments.Any(fragment => message.Contains(fragment, StringComparison.Ordinal));

    private static SqliteCommand CreateCommandWithTransaction(
        SqliteConnectionLease lease,
        SqliteTransaction? localTransaction)
    {
        var command = lease.CreateCommand();
        if (localTransaction is not null)
        {
            command.Transaction = localTransaction;
        }

        return command;
    }

    private static async Task<bool> CountIsPositiveAsync(SqliteCommand cmd, CancellationToken ct)
    {
        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture) > 0;
    }

    private static (int PageNumber, int PageSize, long Offset) NormalizePaging(int pageNumber, int pageSize)
    {
        var normalizedPageNumber = Math.Max(pageNumber, 1);
        var normalizedPageSize = Math.Clamp(pageSize, 1, DefaultMaxPageSize);
        return (normalizedPageNumber, normalizedPageSize, ((long)normalizedPageNumber - 1) * normalizedPageSize);
    }

    private static async Task<int> CountAsync(
        SqliteConnectionLease lease,
        string sql,
        Action<SqliteCommand> bindFilter,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = sql;
        bindFilter(cmd);
        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<List<T>> QueryAsync<T>(
        SqliteConnectionLease lease,
        string sql,
        Action<SqliteCommand> bind,
        Func<SqliteDataReader, T> map,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = sql;
        bind(cmd);
        var items = new List<T>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(map(reader));
        }

        return items;
    }

    // ------------------------------------------------------------------ parsing helpers

    private static TEnum ParseEnum<TEnum>(string value)
        where TEnum : struct, Enum =>
        Enum.Parse<TEnum>(value, ignoreCase: false);

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string FormatUtc(DateTime value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static object FormatNullableUtc(DateTime? value) =>
        value.HasValue ? (object)FormatUtc(value.Value) : DBNull.Value;

    private static string? GetNullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateTime? GetNullableUtc(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : ParseUtc(reader.GetString(ordinal));
}
