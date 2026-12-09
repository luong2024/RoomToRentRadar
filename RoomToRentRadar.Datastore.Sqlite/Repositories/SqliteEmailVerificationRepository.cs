using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence for hashed email verification OTPs (BR-AUTH-09, T13.10, migration 0015).
/// Joins ambient <see cref="Transactions.SqliteUnitOfWork"/> transactions via <see cref="SqliteConnectionLease"/>.
/// </summary>
public sealed class SqliteEmailVerificationRepository : IEmailVerificationRepository
{
    private const string SelectColumns = """
        Id, UserId, CodeHash, AttemptCount, CreatedAtUtc, ExpiresAtUtc, UsedAtUtc, RevokedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteEmailVerificationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task AddAsync(EmailVerificationCode code, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(code);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO EmailVerificationCodes (
                Id, UserId, CodeHash, AttemptCount, CreatedAtUtc, ExpiresAtUtc, UsedAtUtc, RevokedAtUtc, Version
            ) VALUES (
                @id, @userId, @codeHash, @attemptCount, @createdAtUtc, @expiresAtUtc, @usedAtUtc, @revokedAtUtc, @version
            );
            """;
        BindParameters(cmd, code);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<EmailVerificationCode?> GetLatestByUserIdAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM EmailVerificationCodes
            WHERE UserId = @userId
            ORDER BY CreatedAtUtc DESC, rowid DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@userId", userId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<EmailVerificationCode?> GetLatestActiveByUserIdAsync(string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM EmailVerificationCodes
            WHERE UserId = @userId
              AND UsedAtUtc IS NULL
              AND RevokedAtUtc IS NULL
            ORDER BY CreatedAtUtc DESC, rowid DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@userId", userId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task UpdateAsync(EmailVerificationCode code, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(code);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        // GUARDRAILS 1.5.2: optimistic concurrency on Version.
        cmd.CommandText = """
            UPDATE EmailVerificationCodes SET
                AttemptCount = @attemptCount,
                UsedAtUtc = @usedAtUtc,
                RevokedAtUtc = @revokedAtUtc,
                Version = @expectedVersion + 1
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", code.Id);
        cmd.Parameters.AddWithValue("@attemptCount", code.AttemptCount);
        cmd.Parameters.AddWithValue("@usedAtUtc", code.UsedAtUtc.HasValue
            ? code.UsedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@revokedAtUtc", code.RevokedAtUtc.HasValue
            ? code.RevokedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@expectedVersion", code.Version);

        var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (rows == 0)
        {
            throw new ConcurrencyConflictException(
                $"Optimistic concurrency conflict updating email verification code '{code.Id}'.");
        }

        code.MarkPersisted();
    }

    public async Task RevokeActiveByUserIdAsync(string userId, DateTime revokedAtUtc, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE EmailVerificationCodes SET
                RevokedAtUtc = @revokedAtUtc,
                Version = Version + 1
            WHERE UserId = @userId
              AND UsedAtUtc IS NULL
              AND RevokedAtUtc IS NULL;
            """;
        cmd.Parameters.AddWithValue("@userId", userId.Trim());
        cmd.Parameters.AddWithValue("@revokedAtUtc", revokedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindParameters(SqliteCommand cmd, EmailVerificationCode code)
    {
        cmd.Parameters.AddWithValue("@id", code.Id);
        cmd.Parameters.AddWithValue("@userId", code.UserId);
        cmd.Parameters.AddWithValue("@codeHash", code.CodeHash);
        cmd.Parameters.AddWithValue("@attemptCount", code.AttemptCount);
        cmd.Parameters.AddWithValue("@createdAtUtc", code.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@expiresAtUtc", code.ExpiresAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@usedAtUtc", code.UsedAtUtc.HasValue
            ? code.UsedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@revokedAtUtc", code.RevokedAtUtc.HasValue
            ? code.RevokedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@version", code.Version);
    }

    private static EmailVerificationCode Map(SqliteDataReader reader)
    {
        return EmailVerificationCode.Reconstitute(
            id: reader.GetString(0),
            userId: reader.GetString(1),
            codeHash: reader.GetString(2),
            attemptCount: reader.GetInt32(3),
            createdAtUtc: ParseUtc(reader.GetString(4)),
            expiresAtUtc: ParseUtc(reader.GetString(5)),
            usedAtUtc: reader.IsDBNull(6) ? null : ParseUtc(reader.GetString(6)),
            revokedAtUtc: reader.IsDBNull(7) ? null : ParseUtc(reader.GetString(7)),
            version: reader.GetInt32(8));
    }

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
