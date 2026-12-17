using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

public sealed class SqliteAssistantPendingActionRepository : IAssistantPendingActionRepository
{
    private const string SelectColumns = """
        Id, ConversationId, UserId, EffectiveRole, ToolName, ArgumentsJson,
        PreviewTitle, PreviewSummary, ChangesJson, TargetEntityId, TargetConcurrencyToken,
        Status, ExpiresAtUtc, ResolvedAtUtc, CreatedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteAssistantPendingActionRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<AssistantPendingAction?> GetByIdAsync(string actionId, CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM AssistantPendingActions
            WHERE Id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", actionId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return ReadAction(reader);
    }

    public async Task<IReadOnlyDictionary<string, AssistantPendingAction>> GetByIdsAsync(
        IReadOnlyList<string> actionIds,
        CancellationToken ct = default)
    {
        if (actionIds.Count == 0)
        {
            return new Dictionary<string, AssistantPendingAction>(StringComparer.Ordinal);
        }

        var distinctIds = actionIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<string, AssistantPendingAction>(StringComparer.Ordinal);
        }

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;

        var paramNames = new string[distinctIds.Length];
        for (var i = 0; i < distinctIds.Length; i++)
        {
            paramNames[i] = $"@id{i}";
            cmd.Parameters.AddWithValue(paramNames[i], distinctIds[i]);
        }

        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM AssistantPendingActions
            WHERE Id IN ({string.Join(", ", paramNames)});
            """;

        var result = new Dictionary<string, AssistantPendingAction>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var action = ReadAction(reader);
            result[action.Id] = action;
        }

        return result;
    }

    public async Task AddAsync(AssistantPendingAction action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            INSERT INTO AssistantPendingActions
                (Id, ConversationId, UserId, EffectiveRole, ToolName, ArgumentsJson,
                 PreviewTitle, PreviewSummary, ChangesJson, TargetEntityId, TargetConcurrencyToken,
                 Status, ExpiresAtUtc, ResolvedAtUtc, CreatedAtUtc, Version)
            VALUES
                (@id, @conversationId, @userId, @effectiveRole, @toolName, @argumentsJson,
                 @previewTitle, @previewSummary, @changesJson, @targetEntityId, @targetConcurrencyToken,
                 @status, @expiresAtUtc, @resolvedAtUtc, @createdAtUtc, @version);
            """;
        cmd.Parameters.AddWithValue("@id", action.Id);
        cmd.Parameters.AddWithValue("@conversationId", action.ConversationId);
        cmd.Parameters.AddWithValue("@userId", action.UserId);
        cmd.Parameters.AddWithValue("@effectiveRole", action.EffectiveRole.ToString());
        cmd.Parameters.AddWithValue("@toolName", action.ToolName);
        cmd.Parameters.AddWithValue("@argumentsJson", action.ArgumentsJson);
        cmd.Parameters.AddWithValue("@previewTitle", action.PreviewTitle);
        cmd.Parameters.AddWithValue("@previewSummary", action.PreviewSummary);
        cmd.Parameters.AddWithValue("@changesJson", action.ChangesJson);
        cmd.Parameters.AddWithValue("@targetEntityId", action.TargetEntityId);
        cmd.Parameters.AddWithValue("@targetConcurrencyToken", (object?)action.TargetConcurrencyToken ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", action.Status.ToString());
        cmd.Parameters.AddWithValue("@expiresAtUtc", FormatUtc(action.ExpiresAtUtc));
        cmd.Parameters.AddWithValue("@resolvedAtUtc", action.ResolvedAtUtc.HasValue ? FormatUtc(action.ResolvedAtUtc.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(action.CreatedAtUtc));
        cmd.Parameters.AddWithValue("@version", action.Version);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> TryUpdateAsync(
        AssistantPendingAction action,
        int expectedVersion,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            UPDATE AssistantPendingActions
            SET Status = @status,
                ResolvedAtUtc = @resolvedAtUtc,
                Version = @newVersion
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", action.Id);
        cmd.Parameters.AddWithValue("@status", action.Status.ToString());
        cmd.Parameters.AddWithValue("@resolvedAtUtc", action.ResolvedAtUtc.HasValue ? FormatUtc(action.ResolvedAtUtc.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("@newVersion", action.Version);
        cmd.Parameters.AddWithValue("@expectedVersion", expectedVersion);

        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows == 1;
    }

    private static AssistantPendingAction ReadAction(SqliteDataReader reader) =>
        AssistantPendingAction.Rehydrate(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            Enum.Parse<AssistantEffectiveRole>(reader.GetString(3), ignoreCase: true),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.GetString(7),
            reader.GetString(8),
            reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            Enum.Parse<AssistantPendingActionStatus>(reader.GetString(11), ignoreCase: true),
            ParseUtc(reader.GetString(12)),
            reader.IsDBNull(13) ? null : ParseUtc(reader.GetString(13)),
            ParseUtc(reader.GetString(14)),
            reader.GetInt32(15));

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseUtc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}
