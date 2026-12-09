using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence for temporary pending Local registrations awaiting OTP confirmation (BR-AUTH-09, T13.10 Rev 2).
/// Joins ambient <see cref="Transactions.SqliteUnitOfWork"/> transactions via <see cref="SqliteConnectionLease"/>.
/// </summary>
public sealed class SqlitePendingEmailRegistrationRepository : IPendingEmailRegistrationRepository
{
    private const string SelectColumns = """
        Id, Email, FullName, PasswordHash, Role, PhoneNumber, StudentCode, PreferredLanguage,
        TermsVersion, TermsAcceptedAtUtc, CodeHash, AttemptCount, CreatedAtUtc, ExpiresAtUtc,
        CompletedAtUtc, RevokedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqlitePendingEmailRegistrationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task AddAsync(PendingEmailRegistration pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PendingEmailRegistrations (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, PhoneNumber, StudentCode,
                PreferredLanguage, TermsVersion, TermsAcceptedAtUtc, CodeHash, AttemptCount,
                CreatedAtUtc, ExpiresAtUtc, CompletedAtUtc, RevokedAtUtc, Version
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, @passwordHash, @role, @phoneNumber, @studentCode,
                @preferredLanguage, @termsVersion, @termsAcceptedAtUtc, @codeHash, @attemptCount,
                @createdAtUtc, @expiresAtUtc, @completedAtUtc, @revokedAtUtc, @version
            );
            """;
        BindParameters(cmd, pending);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<PendingEmailRegistration?> GetLatestByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        var normalized = normalizedEmail.Trim().ToLowerInvariant();

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM PendingEmailRegistrations
            WHERE NormalizedEmail = @email
            ORDER BY CreatedAtUtc DESC, rowid DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@email", normalized);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<PendingEmailRegistration?> GetLatestActiveByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        var normalized = normalizedEmail.Trim().ToLowerInvariant();

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM PendingEmailRegistrations
            WHERE NormalizedEmail = @email
              AND CompletedAtUtc IS NULL
              AND RevokedAtUtc IS NULL
            ORDER BY CreatedAtUtc DESC, rowid DESC
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@email", normalized);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task UpdateAsync(PendingEmailRegistration pending, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pending);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        // GUARDRAILS 1.5.2: optimistic concurrency on Version.
        cmd.CommandText = """
            UPDATE PendingEmailRegistrations SET
                AttemptCount = @attemptCount,
                CompletedAtUtc = @completedAtUtc,
                RevokedAtUtc = @revokedAtUtc,
                Version = @expectedVersion + 1
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", pending.Id);
        cmd.Parameters.AddWithValue("@attemptCount", pending.AttemptCount);
        cmd.Parameters.AddWithValue("@completedAtUtc", pending.CompletedAtUtc.HasValue
            ? pending.CompletedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@revokedAtUtc", pending.RevokedAtUtc.HasValue
            ? pending.RevokedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@expectedVersion", pending.Version);

        var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (rows == 0)
        {
            throw new ConcurrencyConflictException(
                $"Optimistic concurrency conflict updating pending email registration '{pending.Id}'.");
        }

        pending.MarkPersisted();
    }

    public async Task RevokeActiveByEmailAsync(string normalizedEmail, DateTime revokedAtUtc, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedEmail);
        var normalized = normalizedEmail.Trim().ToLowerInvariant();

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE PendingEmailRegistrations SET
                RevokedAtUtc = @revokedAtUtc,
                Version = Version + 1
            WHERE NormalizedEmail = @email
              AND CompletedAtUtc IS NULL
              AND RevokedAtUtc IS NULL;
            """;
        cmd.Parameters.AddWithValue("@email", normalized);
        cmd.Parameters.AddWithValue("@revokedAtUtc", revokedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void BindParameters(SqliteCommand cmd, PendingEmailRegistration pending)
    {
        cmd.Parameters.AddWithValue("@id", pending.Id);
        cmd.Parameters.AddWithValue("@email", pending.Email.Value);
        cmd.Parameters.AddWithValue("@normalizedEmail", pending.Email.Value);
        cmd.Parameters.AddWithValue("@fullName", pending.FullName);
        cmd.Parameters.AddWithValue("@passwordHash", pending.PasswordHash);
        cmd.Parameters.AddWithValue("@role", pending.Role.ToString());
        cmd.Parameters.AddWithValue("@phoneNumber", (object?)pending.PhoneNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@studentCode", (object?)pending.StudentCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@preferredLanguage", pending.PreferredLanguage);
        cmd.Parameters.AddWithValue("@termsVersion", pending.TermsVersion);
        cmd.Parameters.AddWithValue("@termsAcceptedAtUtc", pending.TermsAcceptedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@codeHash", pending.CodeHash);
        cmd.Parameters.AddWithValue("@attemptCount", pending.AttemptCount);
        cmd.Parameters.AddWithValue("@createdAtUtc", pending.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@expiresAtUtc", pending.ExpiresAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@completedAtUtc", pending.CompletedAtUtc.HasValue
            ? pending.CompletedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@revokedAtUtc", pending.RevokedAtUtc.HasValue
            ? pending.RevokedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@version", pending.Version);
    }

    private static PendingEmailRegistration Map(SqliteDataReader reader)
    {
        return PendingEmailRegistration.Reconstitute(
            id: reader.GetString(0),
            email: reader.GetString(1),
            fullName: reader.GetString(2),
            passwordHash: reader.GetString(3),
            role: Enum.Parse<UserRole>(reader.GetString(4), ignoreCase: true),
            phoneNumber: reader.IsDBNull(5) ? null : reader.GetString(5),
            studentCode: reader.IsDBNull(6) ? null : reader.GetString(6),
            preferredLanguage: reader.GetString(7),
            termsVersion: reader.GetString(8),
            termsAcceptedAtUtc: ParseUtc(reader.GetString(9)),
            codeHash: reader.GetString(10),
            attemptCount: reader.GetInt32(11),
            createdAtUtc: ParseUtc(reader.GetString(12)),
            expiresAtUtc: ParseUtc(reader.GetString(13)),
            completedAtUtc: reader.IsDBNull(14) ? null : ParseUtc(reader.GetString(14)),
            revokedAtUtc: reader.IsDBNull(15) ? null : ParseUtc(reader.GetString(15)),
            version: reader.GetInt32(16));
    }

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
