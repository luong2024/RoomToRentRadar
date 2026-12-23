using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Models.Deposits;

namespace RoomToRentRadar.Services.Deposits;

/// <summary>
/// HTTP implementation of <see cref="IDepositPaymentService"/> aligned with Backend T21.1 <c>DepositsController</c>.
/// Uses the shared <see cref="RoomToRentRadar.Infrastructure.Api.AuthenticationHeaderHandler"/> pipeline
/// for bearer tokens and session-isolated auto-refresh.
/// </summary>
public sealed class DepositPaymentService : IDepositPaymentService
{
    public const string DepositsEndpoint = "api/v1/deposits";
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly TimeSpan _requestTimeout;

    public DepositPaymentService(HttpClient httpClient, TimeSpan? requestTimeout = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        var timeout = requestTimeout ?? DefaultRequestTimeout;
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout), "Request timeout must be positive.");
        }

        _requestTimeout = timeout;
    }

    public async Task<CreateDepositResponse> CreateDepositTransactionAsync(
        string roomId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new ArgumentException("RoomId is required.", nameof(roomId));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, DepositsEndpoint)
        {
            Content = JsonContent.Create(new CreateDepositTransactionRequest(roomId.Trim()), options: SerializerOptions)
        };
        request.Headers.TryAddWithoutValidation(IdempotencyKeyHeader, idempotencyKey.Trim());

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_requestTimeout);

        try
        {
            using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK or HttpStatusCode.Accepted)
            {
                var dto = await ReadTransactionAsync(response, timeoutCts.Token);
                return new CreateDepositResponse(
                    Transaction: dto,
                    IsIdempotentReplay: response.StatusCode == HttpStatusCode.OK,
                    IsUncertainAccepted: response.StatusCode == HttpStatusCode.Accepted);
            }

            throw await CreateApiExceptionAsync(response, timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException("Deposit transaction creation request timed out.", ex);
        }
    }

    public async Task<DepositTransactionDto> GetDepositTransactionAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (transactionId == Guid.Empty)
        {
            throw new ArgumentException("TransactionId must not be empty.", nameof(transactionId));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{DepositsEndpoint}/{transactionId:D}");
        return await SendTransactionRequestAsync(request, cancellationToken);
    }

    public async Task<DepositTransactionDto> ReconcilePaymentAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (transactionId == Guid.Empty)
        {
            throw new ArgumentException("TransactionId must not be empty.", nameof(transactionId));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{DepositsEndpoint}/{transactionId:D}/reconcile");
        return await SendTransactionRequestAsync(request, cancellationToken);
    }

    public async Task<DepositNotificationsPageDto> GetNotificationsAsync(
        string? cursor, CancellationToken cancellationToken = default)
    {
        var endpoint = $"{DepositsEndpoint}/notifications";
        if (cursor is not null)
        {
            endpoint += $"?before={Uri.EscapeDataString(cursor)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        var page = await SendDepositRequestAsync<DepositNotificationsPageDto>(request, cancellationToken);
        if (page?.Items is null || page.Items.Any(item => item is null || item.TransactionId == Guid.Empty ||
            string.IsNullOrWhiteSpace(item.RoomTitle) || string.IsNullOrWhiteSpace(item.TransactionCode) ||
            item.CreatedAtUtc == default || item.Status is not ("Succeeded" or "Expired" or "RequiresManualReview")))
        {
            throw new JsonException("Invalid deposit notification response.");
        }

        return page;
    }

    public async Task<DepositHistoryPageDto> GetHistoryAsync(
        DepositHistoryCursor? cursor, CancellationToken cancellationToken = default)
    {
        var endpoint = $"{DepositsEndpoint}/history";
        if (cursor is not null)
        {
            var timestamp = Uri.EscapeDataString(cursor.CreatedAtUtc.ToString("O"));
            endpoint += $"?beforeCreatedAtUtc={timestamp}&beforeTransactionId={cursor.TransactionId:D}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        var page = await SendDepositRequestAsync<DepositHistoryPageDto>(request, cancellationToken);
        return page is { Items: not null } ? page : throw new JsonException("Deposit history did not contain items.");
    }

    public async Task<DepositSummaryDto?> GetActiveDepositAsync(
        string roomId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"{DepositsEndpoint}/active?roomId={Uri.EscapeDataString(roomId.Trim())}");

        var deposit = await SendDepositRequestAsync<DepositSummaryDto>(request, cancellationToken, allowNoContent: true);
        if (deposit is not null && (deposit.TransactionId == Guid.Empty ||
            !string.Equals(deposit.RoomId, roomId.Trim(), StringComparison.Ordinal)))
        {
            throw new JsonException("Active deposit did not match the requested room.");
        }

        return deposit;
    }

    public async Task<DepositPaymentDetailsDto> GetPaymentDetailsAsync(
        Guid transactionId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(transactionId, Guid.Empty);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{DepositsEndpoint}/{transactionId:D}/payment-details");
        var details = await SendDepositRequestAsync<DepositPaymentDetailsDto>(request, cancellationToken);
        return details is not null && details.TransactionId == transactionId
            ? details
            : throw new JsonException("Payment details did not match the requested deposit.");
    }

    public async Task<DepositSummaryDto> CancelDepositAsync(
        Guid transactionId, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(transactionId, Guid.Empty);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{DepositsEndpoint}/{transactionId:D}/cancel");
        var deposit = await SendDepositRequestAsync<DepositSummaryDto>(request, cancellationToken);
        return deposit is not null && deposit.TransactionId == transactionId
            ? deposit
            : throw new JsonException("Cancelled deposit did not match the requested transaction.");
    }

    private async Task<T?> SendDepositRequestAsync<T>(
        HttpRequestMessage request, CancellationToken cancellationToken, bool allowNoContent = false) where T : class
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_requestTimeout);

        try
        {
            using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
            if (allowNoContent && response.StatusCode == HttpStatusCode.NoContent)
            {
                return null;
            }

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return await response.Content.ReadFromJsonAsync<T>(SerializerOptions, timeoutCts.Token)
                    ?? throw new JsonException("Deposit response was empty.");
            }

            throw await CreateApiExceptionAsync(response, timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException("Deposit request timed out.", ex);
        }
    }

    private async Task<DepositTransactionDto> SendTransactionRequestAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_requestTimeout);

        try
        {
            using var response = await _httpClient.SendAsync(request, timeoutCts.Token);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return await ReadTransactionAsync(response, timeoutCts.Token);
            }

            throw await CreateApiExceptionAsync(response, timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new TimeoutException("Deposit status request timed out.", ex);
        }
    }

    private static async Task<DepositTransactionDto> ReadTransactionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var dto = await response.Content.ReadFromJsonAsync<DepositTransactionDto>(SerializerOptions, cancellationToken);
        if (dto is null || dto.TransactionId == Guid.Empty)
        {
            throw new JsonException("Deposit transaction response was empty or missing transactionId.");
        }

        return dto;
    }

    private static async Task<DepositApiException> CreateApiExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string? errorCode = null;
        Guid? transactionId = null;
        string? transactionCode = null;
        IReadOnlyDictionary<string, string[]>? validationErrors = null;

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is "application/problem+json" or "application/json")
        {
            try
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        var root = doc.RootElement;
                        errorCode = TryGetString(root, "code");
                        transactionCode = TryGetString(root, "transactionCode");

                        var rawTxId = TryGetString(root, "transactionId");
                        if (Guid.TryParse(rawTxId, out var parsedTxId) && parsedTxId != Guid.Empty)
                        {
                            transactionId = parsedTxId;
                        }

                        validationErrors = TryReadValidationErrors(root);
                    }
                }
            }
            catch (JsonException)
            {
                // Reverse proxies or fallback handlers may return non-JSON bodies on error responses.
            }
        }

        var retryAfter = ParseRetryAfter(response);
        return new DepositApiException(
            response.StatusCode,
            errorCode,
            retryAfter,
            transactionId,
            transactionCode,
            validationErrors);
    }

    private static TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null)
        {
            return null;
        }

        if (header.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta;
        }

        if (header.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero)
            {
                return delay;
            }
        }

        return null;
    }

    private static string? TryGetString(JsonElement root, string propertyName)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                var value = property.Value.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string[]>? TryReadValidationErrors(JsonElement root)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, "errors", StringComparison.OrdinalIgnoreCase) ||
                property.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in property.Value.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var messages = field.Value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString())
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .Select(text => text!.Trim())
                    .ToArray();

                if (messages.Length > 0)
                {
                    result[field.Name] = messages;
                }
            }

            return result.Count > 0 ? result : null;
        }

        return null;
    }
}
