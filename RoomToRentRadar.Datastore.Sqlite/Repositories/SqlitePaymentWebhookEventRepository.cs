using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// Append-only, zero-PII SQLite storage of normalized provider webhook evidence
/// (<c>docs/erd.md</c> §4.26, BR-PAY-09..11). Accepted events deduplicate on the partial unique
/// <c>(Provider, ProviderEventKey)</c> index; rejected-auth rows always append and never carry raw payloads.
/// </summary>
public sealed class SqlitePaymentWebhookEventRepository : IPaymentWebhookEventRepository
{
    private const int SqliteConstraintErrorCode = 19;

    private const string SelectColumns = """
        Id, Provider, ProviderEventKey, PayloadSha256, PaymentOrderId, PaymentAttemptId,
        AuthenticationResult, ProcessingStatus, ProviderNotificationType, ProviderOrderInvoiceNumber,
        ProviderTransactionRef, ProviderOrderStatus, ProviderTransactionStatus, ReportedAmountRaw,
        ReportedCurrency, NoteCode, ReceivedAtUtc, ProcessedAtUtc
        """;

    private readonly SqliteDbContext _dbContext;

    public SqlitePaymentWebhookEventRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<bool> TryAppendAsync(PaymentWebhookEvent webhookEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(webhookEvent);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PaymentWebhookEvents (
                Id, Provider, ProviderEventKey, PayloadSha256, PaymentOrderId, PaymentAttemptId,
                AuthenticationResult, ProcessingStatus, ProviderNotificationType, ProviderOrderInvoiceNumber,
                ProviderTransactionRef, ProviderOrderStatus, ProviderTransactionStatus, ReportedAmountRaw,
                ReportedCurrency, NoteCode, ReceivedAtUtc, ProcessedAtUtc
            ) VALUES (
                @id, @provider, @providerEventKey, @payloadSha256, @paymentOrderId, @paymentAttemptId,
                @authenticationResult, @processingStatus, @providerNotificationType, @providerOrderInvoiceNumber,
                @providerTransactionRef, @providerOrderStatus, @providerTransactionStatus, @reportedAmountRaw,
                @reportedCurrency, @noteCode, @receivedAtUtc, @processedAtUtc
            );
            """;
        BindParameters(cmd, webhookEvent);

        try
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException ex) when (
            webhookEvent.AuthenticationResult == PaymentWebhookAuthenticationResult.Accepted &&
            IsAcceptedEventDuplicate(ex))
        {
            return false;
        }
    }

    public async Task<PaymentWebhookEvent?> GetByProviderEventKeyAsync(
        PaymentProvider provider,
        string providerEventKey,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerEventKey);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM PaymentWebhookEvents
            WHERE Provider = @provider
              AND ProviderEventKey = @providerEventKey
              AND AuthenticationResult = @acceptedResult
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@provider", provider.ToString());
        cmd.Parameters.AddWithValue("@providerEventKey", providerEventKey);
        cmd.Parameters.AddWithValue("@acceptedResult", PaymentWebhookAuthenticationResult.Accepted.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return Map(reader);
    }

    public async Task<IReadOnlyList<PaymentWebhookEvent>> ListByOrderIdAsync(
        string paymentOrderId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM PaymentWebhookEvents
            WHERE PaymentOrderId = @paymentOrderId
            ORDER BY ReceivedAtUtc ASC, Id ASC;
            """;
        cmd.Parameters.AddWithValue("@paymentOrderId", paymentOrderId);

        var events = new List<PaymentWebhookEvent>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            events.Add(Map(reader));
        }

        return events;
    }

    private static bool IsAcceptedEventDuplicate(SqliteException ex) =>
        ex.SqliteErrorCode == SqliteConstraintErrorCode &&
        ex.Message.Contains("UNIQUE constraint failed", StringComparison.Ordinal) &&
        (ex.Message.Contains("UX_PaymentWebhookEvents_Provider_EventKey", StringComparison.Ordinal) ||
         ex.Message.Contains("PaymentWebhookEvents.ProviderEventKey", StringComparison.Ordinal));

    private static void BindParameters(SqliteCommand cmd, PaymentWebhookEvent webhookEvent)
    {
        cmd.Parameters.AddWithValue("@id", webhookEvent.Id);
        cmd.Parameters.AddWithValue("@provider", webhookEvent.Provider.ToString());
        cmd.Parameters.AddWithValue("@providerEventKey", (object?)webhookEvent.ProviderEventKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@payloadSha256", webhookEvent.PayloadSha256);
        cmd.Parameters.AddWithValue("@paymentOrderId", (object?)webhookEvent.PaymentOrderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@paymentAttemptId", (object?)webhookEvent.PaymentAttemptId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@authenticationResult", webhookEvent.AuthenticationResult.ToString());
        cmd.Parameters.AddWithValue("@processingStatus", webhookEvent.ProcessingStatus.ToString());
        cmd.Parameters.AddWithValue("@providerNotificationType", (object?)webhookEvent.ProviderNotificationType ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerOrderInvoiceNumber", (object?)webhookEvent.ProviderOrderInvoiceNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerTransactionRef", (object?)webhookEvent.ProviderTransactionRef ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerOrderStatus", (object?)webhookEvent.ProviderOrderStatus ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@providerTransactionStatus", (object?)webhookEvent.ProviderTransactionStatus ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reportedAmountRaw", (object?)webhookEvent.ReportedAmountRaw ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reportedCurrency", (object?)webhookEvent.ReportedCurrency ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@noteCode", (object?)webhookEvent.NoteCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@receivedAtUtc", FormatUtc(webhookEvent.ReceivedAtUtc));
        cmd.Parameters.AddWithValue("@processedAtUtc", FormatNullableUtc(webhookEvent.ProcessedAtUtc));
    }

    private static PaymentWebhookEvent Map(SqliteDataReader reader) =>
        PaymentWebhookEvent.Rehydrate(
            id: reader.GetString(0),
            provider: ParseEnum<PaymentProvider>(reader.GetString(1)),
            providerEventKey: GetNullableString(reader, 2),
            payloadSha256: reader.GetString(3),
            paymentOrderId: GetNullableString(reader, 4),
            paymentAttemptId: GetNullableString(reader, 5),
            authenticationResult: ParseEnum<PaymentWebhookAuthenticationResult>(reader.GetString(6)),
            processingStatus: ParseEnum<PaymentWebhookProcessingStatus>(reader.GetString(7)),
            providerNotificationType: GetNullableString(reader, 8),
            providerOrderInvoiceNumber: GetNullableString(reader, 9),
            providerTransactionRef: GetNullableString(reader, 10),
            providerOrderStatus: GetNullableString(reader, 11),
            providerTransactionStatus: GetNullableString(reader, 12),
            reportedAmountRaw: GetNullableString(reader, 13),
            reportedCurrency: GetNullableString(reader, 14),
            noteCode: GetNullableString(reader, 15),
            receivedAtUtc: ParseUtc(reader.GetString(16)),
            processedAtUtc: GetNullableUtc(reader, 17));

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
