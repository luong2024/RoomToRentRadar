using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

public sealed class SqliteUserRepository : IUserRepository, ISsoUserLookupRepository, IAdminUserQueryRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteUserRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<User?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            return await ReadUserByPredicateAsync(conn, "WHERE Id = @id", ("@id", id), ct);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        var normalized = normalizedEmail.Trim().ToLowerInvariant();
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            return await ReadUserByPredicateAsync(conn, "WHERE NormalizedEmail = @email", ("@email", normalized), ct);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<User?> GetBySsoSubjectIdAsync(string ssoSubjectId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ssoSubjectId))
        {
            return null;
        }

        var trimmed = ssoSubjectId.Trim();
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            return await ReadUserByPredicateAsync(conn, "WHERE SsoSubjectId = @ssoSubjectId", ("@ssoSubjectId", trimmed), ct);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<User?> GetByRefreshTokenHashAsync(string refreshTokenHash, CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT UserId FROM UserRefreshTokens WHERE TokenHash = @tokenHash LIMIT 1;";
            cmd.Parameters.AddWithValue("@tokenHash", refreshTokenHash);

            var userIdObj = await cmd.ExecuteScalarAsync(ct);
            if (userIdObj is not string userId || string.IsNullOrWhiteSpace(userId))
            {
                return null;
            }

            return await ReadUserByPredicateAsync(conn, "WHERE Id = @id", ("@id", userId), ct);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<bool> ExistsByEmailAsync(string normalizedEmail, CancellationToken ct = default)
    {
        var normalized = normalizedEmail.Trim().ToLowerInvariant();
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(1) FROM Users WHERE NormalizedEmail = @email;";
            cmd.Parameters.AddWithValue("@email", normalized);

            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            return count > 0;
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task AddAsync(User user, CancellationToken ct = default)
    {
        var ambient = SqliteAmbientTransaction.Current;
        if (ambient is not null)
        {
            await InsertUserCoreAsync(ambient.Connection, ambient.Transaction, user, ct);
            return;
        }

        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var tx = conn.BeginTransaction();
            try
            {
                await InsertUserCoreAsync(conn, tx, user, ct);
                await tx.CommitAsync(ct);
            }
            catch (DuplicateEmailException)
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    private static async Task InsertUserCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        User user,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Users (
                    Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                    SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                    LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                    TermsAcceptedAtUtc, TermsVersion, LandlordVerificationStatus, LandlordRejectionReason,
                    IsLockedByAdmin, AdminLockReason, AdminLockedAtUtc, IsEmailVerified, EmailVerifiedAtUtc, Version
                ) VALUES (
                    @id, @email, @normalizedEmail, @fullName, @passwordHash, @role, @authProvider,
                    @ssoSubjectId, @phoneNumber, @studentCode, @isVerified, @failedLoginCount,
                    @lockoutEndUtc, @createdAtUtc, @updatedAtUtc, @selectedCampusId, @preferredLanguage,
                    @termsAcceptedAtUtc, @termsVersion, @landlordVerificationStatus, @landlordRejectionReason,
                    @isLockedByAdmin, @adminLockReason, @adminLockedAtUtc, @isEmailVerified, @emailVerifiedAtUtc, @version
                );
                """;
            BindUserParameters(cmd, user);
            await cmd.ExecuteNonQueryAsync(ct);

            await ReplaceRefreshTokensAsync(conn, tx, user, ct);
        }
        catch (SqliteException ex) when (IsDuplicateEmailViolation(ex))
        {
            throw new DuplicateEmailException(user.Email.Value);
        }
    }

    // SQLITE_CONSTRAINT_UNIQUE = 2067 on Users.NormalizedEmail. FK (787), CHECK (275), NOT NULL (1299), PK (1555) and anything else must propagate as SqliteException.
    private static bool IsDuplicateEmailViolation(SqliteException ex) =>
        ex.SqliteErrorCode == 19
        && ex.SqliteExtendedErrorCode == 2067
        && ex.Message.Contains("Users.NormalizedEmail", StringComparison.Ordinal);

    public async Task UpdateAsync(User user, CancellationToken ct = default)
    {
        var ambient = SqliteAmbientTransaction.Current;
        if (ambient is not null)
        {
            await UpdateUserCoreAsync(ambient.Connection, ambient.Transaction, user, ct);
            user.MarkPersisted();
            return;
        }

        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var tx = conn.BeginTransaction();
            try
            {
                await UpdateUserCoreAsync(conn, tx, user, ct);
                await tx.CommitAsync(ct);
                user.MarkPersisted();
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    private static async Task UpdateUserCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        User user,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        // GUARDRAILS 1.5.2: optimistic concurrency on Version; the SQL bumps it, the aggregate does not.
        cmd.CommandText = """
            UPDATE Users SET
                Email = @email,
                NormalizedEmail = @normalizedEmail,
                FullName = @fullName,
                PasswordHash = @passwordHash,
                Role = @role,
                AuthProvider = @authProvider,
                SsoSubjectId = @ssoSubjectId,
                PhoneNumber = @phoneNumber,
                StudentCode = @studentCode,
                IsVerified = @isVerified,
                FailedLoginCount = @failedLoginCount,
                LockoutEndUtc = @lockoutEndUtc,
                SelectedCampusId = @selectedCampusId,
                PreferredLanguage = @preferredLanguage,
                TermsAcceptedAtUtc = @termsAcceptedAtUtc,
                TermsVersion = @termsVersion,
                LandlordVerificationStatus = @landlordVerificationStatus,
                LandlordRejectionReason = @landlordRejectionReason,
                IsLockedByAdmin = @isLockedByAdmin,
                AdminLockReason = @adminLockReason,
                AdminLockedAtUtc = @adminLockedAtUtc,
                IsEmailVerified = @isEmailVerified,
                EmailVerifiedAtUtc = @emailVerifiedAtUtc,
                Version = @expectedVersion + 1,
                UpdatedAtUtc = @updatedAtUtc
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        BindUserParameters(cmd, user);
        cmd.Parameters.AddWithValue("@expectedVersion", user.Version);

        var rowsAffected = await cmd.ExecuteNonQueryAsync(ct);
        if (rowsAffected == 0)
        {
            throw new ConcurrencyConflictException($"Optimistic concurrency conflict occurred updating user '{user.Id}'.");
        }

        await ReplaceRefreshTokensAsync(conn, tx, user, ct);
    }

    public async Task<PagedResult<User>> ListPendingLandlordsAsync(
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            const string whereClause = "WHERE Role = 'Landlord' AND LandlordVerificationStatus = 'Pending'";

            int totalCount;
            await using (var countCmd = conn.CreateCommand())
            {
                countCmd.CommandText = $"SELECT COUNT(1) FROM Users {whereClause};";
                totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            }

            var items = new List<User>();
            if (totalCount > 0)
            {
                await using var listCmd = conn.CreateCommand();
                listCmd.CommandText = $"""
                    SELECT {UserSelectColumns}
                    FROM Users
                    {whereClause}
                    ORDER BY CreatedAtUtc ASC, Id ASC
                    LIMIT @limit OFFSET @offset;
                    """;
                listCmd.Parameters.AddWithValue("@limit", pageSize);
                listCmd.Parameters.AddWithValue("@offset", (pageNumber - 1) * pageSize);

                await using var reader = await listCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    items.Add(MapUserWithoutTokens(reader));
                }
            }

            return new PagedResult<User>(items, totalCount, pageNumber, pageSize);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    public async Task<PagedResult<User>> ListUsersAsync(
        string? search,
        UserRole? role,
        string? status,
        DateTime utcNow,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            var predicates = new List<string>();
            var parameters = new List<(string Name, object Value)>();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var escaped = EscapeLikePattern(search.Trim().ToLowerInvariant());
                predicates.Add("(LOWER(FullName) LIKE @search ESCAPE '\\' OR NormalizedEmail LIKE @search ESCAPE '\\' OR LOWER(COALESCE(PhoneNumber, '')) LIKE @search ESCAPE '\\')");
                parameters.Add(("@search", $"%{escaped}%"));
            }

            if (role.HasValue)
            {
                predicates.Add("Role = @role");
                parameters.Add(("@role", role.Value.ToString()));
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                var nowIso = utcNow.ToString("O", CultureInfo.InvariantCulture);
                switch (status)
                {
                    case "Locked":
                        predicates.Add("(IsLockedByAdmin = 1 OR (LockoutEndUtc IS NOT NULL AND LockoutEndUtc > @nowUtc))");
                        parameters.Add(("@nowUtc", nowIso));
                        break;
                    case "Active":
                        predicates.Add("(IsLockedByAdmin = 0 AND (LockoutEndUtc IS NULL OR LockoutEndUtc <= @nowUtc))");
                        parameters.Add(("@nowUtc", nowIso));
                        break;
                    case "PendingLandlord":
                        predicates.Add("(Role = 'Landlord' AND LandlordVerificationStatus = 'Pending')");
                        break;
                    case "RejectedLandlord":
                        predicates.Add("(Role = 'Landlord' AND LandlordVerificationStatus = 'Rejected')");
                        break;
                }
            }

            var whereClause = predicates.Count == 0
                ? string.Empty
                : "WHERE " + string.Join(" AND ", predicates);

            int totalCount;
            await using (var countCmd = conn.CreateCommand())
            {
                countCmd.CommandText = $"SELECT COUNT(1) FROM Users {whereClause};";
                foreach (var (name, value) in parameters)
                {
                    countCmd.Parameters.AddWithValue(name, value);
                }

                totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            }

            var items = new List<User>();
            if (totalCount > 0)
            {
                await using var listCmd = conn.CreateCommand();
                listCmd.CommandText = $"""
                    SELECT {UserSelectColumns}
                    FROM Users
                    {whereClause}
                    ORDER BY CreatedAtUtc DESC, Id ASC
                    LIMIT @limit OFFSET @offset;
                    """;
                foreach (var (name, value) in parameters)
                {
                    listCmd.Parameters.AddWithValue(name, value);
                }

                listCmd.Parameters.AddWithValue("@limit", pageSize);
                listCmd.Parameters.AddWithValue("@offset", (pageNumber - 1) * pageSize);

                await using var reader = await listCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    items.Add(MapUserWithoutTokens(reader));
                }
            }

            return new PagedResult<User>(items, totalCount, pageNumber, pageSize);
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    private const string UserSelectColumns = """
        Id, Email, FullName, PasswordHash, Role, AuthProvider, SsoSubjectId,
        PhoneNumber, StudentCode, IsVerified, FailedLoginCount, LockoutEndUtc,
        CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version,
        TermsAcceptedAtUtc, TermsVersion, LandlordVerificationStatus, LandlordRejectionReason,
        IsLockedByAdmin, AdminLockReason, AdminLockedAtUtc, IsEmailVerified, EmailVerifiedAtUtc
        """;

    private static async Task<User?> ReadUserByPredicateAsync(
        SqliteConnection conn,
        string whereClause,
        (string Name, object Value) parameter,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {UserSelectColumns}
            FROM Users
            {whereClause}
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var userWithoutTokens = MapUserWithoutTokens(reader);
        await reader.CloseAsync();

        var tokens = await ReadRefreshTokensAsync(conn, userWithoutTokens.Id, ct);

        return User.Reconstitute(
            id: userWithoutTokens.Id,
            email: userWithoutTokens.Email.Value,
            fullName: userWithoutTokens.FullName,
            passwordHash: userWithoutTokens.PasswordHash,
            role: userWithoutTokens.Role,
            authProvider: userWithoutTokens.AuthProvider,
            ssoSubjectId: userWithoutTokens.SsoSubjectId,
            phoneNumber: userWithoutTokens.PhoneNumber,
            studentCode: userWithoutTokens.StudentCode,
            isVerified: userWithoutTokens.IsVerified,
            failedLoginCount: userWithoutTokens.FailedLoginCount,
            lockoutEndUtc: userWithoutTokens.LockoutEndUtc,
            createdAtUtc: userWithoutTokens.CreatedAtUtc,
            updatedAtUtc: userWithoutTokens.UpdatedAtUtc,
            refreshTokens: tokens,
            selectedCampusId: userWithoutTokens.SelectedCampusId,
            preferredLanguage: userWithoutTokens.PreferredLanguage,
            version: userWithoutTokens.Version,
            termsAcceptedAtUtc: userWithoutTokens.TermsAcceptedAtUtc,
            termsVersion: userWithoutTokens.TermsVersion,
            landlordVerificationStatus: userWithoutTokens.LandlordVerificationStatus,
            landlordRejectionReason: userWithoutTokens.LandlordRejectionReason,
            isLockedByAdmin: userWithoutTokens.IsLockedByAdmin,
            adminLockReason: userWithoutTokens.AdminLockReason,
            adminLockedAtUtc: userWithoutTokens.AdminLockedAtUtc,
            isEmailVerified: userWithoutTokens.IsEmailVerified,
            emailVerifiedAtUtc: userWithoutTokens.EmailVerifiedAtUtc);
    }

    private static User MapUserWithoutTokens(SqliteDataReader reader)
    {
        var id = reader.GetString(0);
        var email = reader.GetString(1);
        var fullName = reader.GetString(2);
        var passwordHash = reader.IsDBNull(3) ? null : reader.GetString(3);
        var role = Enum.Parse<UserRole>(reader.GetString(4), ignoreCase: true);
        var authProvider = ParseAuthProvider(reader.GetString(5));
        var ssoSubjectId = reader.IsDBNull(6) ? null : reader.GetString(6);
        var phoneNumber = reader.IsDBNull(7) ? null : reader.GetString(7);
        var studentCode = reader.IsDBNull(8) ? null : reader.GetString(8);
        var isVerified = reader.GetInt64(9) != 0;
        var failedLoginCount = reader.GetInt32(10);
        var lockoutEndUtc = reader.IsDBNull(11) ? (DateTime?)null : ParseUtc(reader.GetString(11));
        var createdAtUtc = ParseUtc(reader.GetString(12));
        var updatedAtUtc = ParseUtc(reader.GetString(13));
        var selectedCampusId = reader.GetString(14);
        var preferredLanguage = reader.GetString(15);
        var version = reader.GetInt32(16);
        var termsAcceptedAtUtc = reader.IsDBNull(17) ? (DateTime?)null : ParseUtc(reader.GetString(17));
        var termsVersion = reader.IsDBNull(18) ? null : reader.GetString(18);
        var landlordVerificationStatus = reader.IsDBNull(19)
            ? (LandlordVerificationStatus?)null
            : Enum.Parse<LandlordVerificationStatus>(reader.GetString(19), ignoreCase: true);
        // Legacy SQL paths may flip Users.IsVerified = 1 without updating LandlordVerificationStatus;
        // reconcile on read so approved landlords remain consistent with BR-AUTH-03 / BR-ADM-01.
        if (role == UserRole.Landlord && isVerified && landlordVerificationStatus != LandlordVerificationStatus.Approved)
        {
            landlordVerificationStatus = LandlordVerificationStatus.Approved;
        }
        var landlordRejectionReason = reader.IsDBNull(20) ? null : reader.GetString(20);
        var isLockedByAdmin = reader.GetInt64(21) != 0;
        var adminLockReason = reader.IsDBNull(22) ? null : reader.GetString(22);
        var adminLockedAtUtc = reader.IsDBNull(23) ? (DateTime?)null : ParseUtc(reader.GetString(23));
        var isEmailVerified = reader.GetInt64(24) != 0;
        var emailVerifiedAtUtc = reader.IsDBNull(25) ? (DateTime?)null : ParseUtc(reader.GetString(25));

        return User.Reconstitute(
            id: id,
            email: email,
            fullName: fullName,
            passwordHash: passwordHash,
            role: role,
            authProvider: authProvider,
            ssoSubjectId: ssoSubjectId,
            phoneNumber: phoneNumber,
            studentCode: studentCode,
            isVerified: isVerified,
            failedLoginCount: failedLoginCount,
            lockoutEndUtc: lockoutEndUtc,
            createdAtUtc: createdAtUtc,
            updatedAtUtc: updatedAtUtc,
            refreshTokens: null,
            selectedCampusId: selectedCampusId,
            preferredLanguage: preferredLanguage,
            version: version,
            termsAcceptedAtUtc: termsAcceptedAtUtc,
            termsVersion: termsVersion,
            landlordVerificationStatus: landlordVerificationStatus,
            landlordRejectionReason: landlordRejectionReason,
            isLockedByAdmin: isLockedByAdmin,
            adminLockReason: adminLockReason,
            adminLockedAtUtc: adminLockedAtUtc,
            isEmailVerified: isEmailVerified,
            emailVerifiedAtUtc: emailVerifiedAtUtc);
    }

    private static string EscapeLikePattern(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (ch is '\\' or '%' or '_')
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static async Task<List<RefreshTokenSession>> ReadRefreshTokensAsync(
        SqliteConnection conn,
        string userId,
        CancellationToken ct)
    {
        var tokens = new List<RefreshTokenSession>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT TokenHash, JwtId, CreatedAtUtc, ExpiresAtUtc, RevokedAtUtc, ReplacedByTokenHash
            FROM UserRefreshTokens
            WHERE UserId = @userId
            ORDER BY CreatedAtUtc ASC;
            """;
        cmd.Parameters.AddWithValue("@userId", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            tokens.Add(new RefreshTokenSession(
                tokenHash: reader.GetString(0),
                jwtId: reader.GetString(1),
                createdAtUtc: ParseUtc(reader.GetString(2)),
                expiresAtUtc: ParseUtc(reader.GetString(3)),
                revokedAtUtc: reader.IsDBNull(4) ? null : ParseUtc(reader.GetString(4)),
                replacedByTokenHash: reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return tokens;
    }

    private static async Task ReplaceRefreshTokensAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        User user,
        CancellationToken ct)
    {
        await using (var deleteCmd = conn.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM UserRefreshTokens WHERE UserId = @userId;";
            deleteCmd.Parameters.AddWithValue("@userId", user.Id);
            await deleteCmd.ExecuteNonQueryAsync(ct);
        }

        foreach (var token in user.RefreshTokens)
        {
            await using var insertCmd = conn.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = """
                INSERT INTO UserRefreshTokens (
                    TokenHash, UserId, JwtId, CreatedAtUtc, ExpiresAtUtc, RevokedAtUtc, ReplacedByTokenHash
                ) VALUES (
                    @tokenHash, @userId, @jwtId, @createdAtUtc, @expiresAtUtc, @revokedAtUtc, @replacedByTokenHash
                );
                """;
            insertCmd.Parameters.AddWithValue("@tokenHash", token.TokenHash);
            insertCmd.Parameters.AddWithValue("@userId", user.Id);
            insertCmd.Parameters.AddWithValue("@jwtId", token.JwtId);
            insertCmd.Parameters.AddWithValue("@createdAtUtc", token.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            insertCmd.Parameters.AddWithValue("@expiresAtUtc", token.ExpiresAtUtc.ToString("O", CultureInfo.InvariantCulture));
            insertCmd.Parameters.AddWithValue("@revokedAtUtc", token.RevokedAtUtc.HasValue
                ? token.RevokedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
                : DBNull.Value);
            insertCmd.Parameters.AddWithValue("@replacedByTokenHash", (object?)token.ReplacedByTokenHash ?? DBNull.Value);
            await insertCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static void BindUserParameters(SqliteCommand cmd, User user)
    {
        cmd.Parameters.AddWithValue("@id", user.Id);
        cmd.Parameters.AddWithValue("@email", user.Email.Value);
        cmd.Parameters.AddWithValue("@normalizedEmail", user.Email.Value);
        cmd.Parameters.AddWithValue("@fullName", user.FullName);
        cmd.Parameters.AddWithValue("@passwordHash", (object?)user.PasswordHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@role", user.Role.ToString());
        cmd.Parameters.AddWithValue("@authProvider", user.AuthProvider.ToString());
        cmd.Parameters.AddWithValue("@ssoSubjectId", (object?)user.SsoSubjectId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@phoneNumber", (object?)user.PhoneNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@studentCode", (object?)user.StudentCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isVerified", user.IsVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@failedLoginCount", user.FailedLoginCount);
        cmd.Parameters.AddWithValue("@lockoutEndUtc", user.LockoutEndUtc.HasValue
            ? user.LockoutEndUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", user.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@updatedAtUtc", user.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@selectedCampusId", user.SelectedCampusId);
        cmd.Parameters.AddWithValue("@preferredLanguage", user.PreferredLanguage);
        cmd.Parameters.AddWithValue("@termsAcceptedAtUtc", user.TermsAcceptedAtUtc.HasValue
            ? user.TermsAcceptedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@termsVersion", (object?)user.TermsVersion ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@landlordVerificationStatus", user.LandlordVerificationStatus.HasValue
            ? user.LandlordVerificationStatus.Value.ToString()
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@landlordRejectionReason", (object?)user.LandlordRejectionReason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isLockedByAdmin", user.IsLockedByAdmin ? 1 : 0);
        cmd.Parameters.AddWithValue("@adminLockReason", (object?)user.AdminLockReason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@adminLockedAtUtc", user.AdminLockedAtUtc.HasValue
            ? user.AdminLockedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@isEmailVerified", user.IsEmailVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@emailVerifiedAtUtc", user.EmailVerifiedAtUtc.HasValue
            ? user.EmailVerifiedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture)
            : DBNull.Value);
        cmd.Parameters.AddWithValue("@version", user.Version);
    }

    // T13.6: map retired legacy 'IctuSso' DB rows to unified AuthProvider.Google on read.
    private static AuthProvider ParseAuthProvider(string raw) =>
        string.Equals(raw, "IctuSso", StringComparison.OrdinalIgnoreCase)
            ? AuthProvider.Google
            : Enum.Parse<AuthProvider>(raw, ignoreCase: true);

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private void ReleaseConnection(SqliteConnection conn)
    {
        if (!_dbContext.OwnsSharedConnection)
        {
            conn.Dispose();
        }
    }
}

