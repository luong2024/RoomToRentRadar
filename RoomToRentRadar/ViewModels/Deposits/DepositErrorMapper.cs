using System.Net;
using System.Text.Json;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Models.Deposits;
using RoomToRentRadar.Services.Deposits;

namespace RoomToRentRadar.ViewModels.Deposits;

/// <summary>
/// Maps transport exceptions, Backend T21.1 ProblemDetails error codes, and gateway failure codes
/// into safe, localized user-facing messages without exposing raw JSON, tokens, or stack traces.
/// </summary>
internal static class DepositErrorMapper
{
    public static string MapException(Exception exception, bool isTransactionLookup = false)
    {
        if (exception is DepositApiException apiEx)
        {
            return MapApiException(apiEx, isTransactionLookup);
        }

        if (exception is DepositAttemptStorageException)
        {
            return Text("Deposit_Error_AttemptStorage");
        }

        if (exception is TimeoutException)
        {
            return Text("Deposit_Error_NetworkTimeout");
        }

        if (exception is HttpRequestException or IOException)
        {
            return Text("Deposit_Error_Network");
        }

        if (exception is JsonException)
        {
            return Text("Deposit_Error_UnreadableResponse");
        }

        return Text("Deposit_Error_Unexpected");
    }

    public static string MapApiException(DepositApiException exception, bool isTransactionLookup = false)
    {
        var code = exception.ErrorCode?.Trim().ToLowerInvariant();
        var retrySeconds = exception.RetryAfter.HasValue
            ? Math.Max(1, (int)Math.Ceiling(exception.RetryAfter.Value.TotalSeconds))
            : (int?)null;

        return exception.StatusCode switch
        {
            HttpStatusCode.BadRequest => code switch
            {
                "room_not_eligible" or "room_landlord_missing" => Text("Deposit_Error_RoomNotEligible"),
                "deposit_not_required" => Text("Deposit_Error_DepositNotRequired"),
                "deposit_amount_out_of_range" or "invalid_deposit_amount" => Text("Deposit_Error_InvalidAmount"),
                _ => Text("Deposit_Error_InvalidRequest")
            },
            HttpStatusCode.Unauthorized => Text("Deposit_Error_SessionExpired"),
            HttpStatusCode.Forbidden => Text("Deposit_Error_AccessDenied"),
            HttpStatusCode.NotFound => code == "deposit_not_found" || isTransactionLookup
                ? Text("Deposit_Error_TransactionNotFound")
                : Text("Deposit_Error_RoomNotFound"),
            HttpStatusCode.Conflict => code switch
            {
                "request_in_progress" => retrySeconds.HasValue
                    ? Format("Deposit_Error_RequestInProgressRetryAfter", retrySeconds.Value)
                    : Text("Deposit_Error_RequestInProgress"),
                "active_deposit_already_exists" => Text("Deposit_Error_ActiveDepositExists"),
                "room_deposit_capacity_reached" or "room_unavailable" => Text("Deposit_Error_RoomUnavailable"),
                "idempotency_key_conflict" => Text("Deposit_Error_IdempotencyConflict"),
                "reconcile_concurrency_conflict" => Text("Deposit_Error_RetryShortly"),
                _ => Text("Deposit_Error_Conflict")
            },
            HttpStatusCode.TooManyRequests => retrySeconds.HasValue
                ? Format("Deposit_Error_RateLimitedRetryAfter", retrySeconds.Value)
                : Text("Deposit_Error_RateLimited"),
            HttpStatusCode.ServiceUnavailable => code switch
            {
                "deposit_payment_disabled" or "payment_gateway_not_configured" or "sandbox_endpoint_violation"
                    => Text("Deposit_Error_PaymentUnavailable"),
                _ => Text("Deposit_Error_ServiceUnavailable")
            },
            HttpStatusCode.GatewayTimeout => Text("Deposit_Error_GatewayTimeout"),
            >= HttpStatusCode.InternalServerError => Text("Deposit_Error_ServerError"),
            _ => Text("Deposit_Error_Unexpected")
        };
    }

    /// <summary>
    /// Maps Backend <see cref="DepositTransactionDto.FailureCode"/> to a safe localized explanation
    /// instead of displaying raw gateway diagnostics.
    /// </summary>
    public static string? MapSafeFailureReason(DepositTransactionDto transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var status = transaction.ParsedStatus;
        if (status == DepositTransactionStatus.RequiresManualReview)
        {
            return Text("Deposit_Result_ManualReviewGuidance");
        }

        if (status != DepositTransactionStatus.Failed)
        {
            return null;
        }

        var code = transaction.FailureCode?.Trim().ToLowerInvariant();
        return code switch
        {
            DepositTransactionDto.MoMoUserCancelledFailureCode => Text("Deposit_FailureReason_CancelledByUser"),
            DepositTransactionDto.StudentCancelledFailureCode => Text("Deposit_CancelledByStudent"),
            "momo_1001" => Text("Deposit_FailureReason_InsufficientFunds"),
            "momo_1005" => Text("Deposit_FailureReason_Expired"),
            "provider_order_not_found" => Text("Deposit_FailureReason_OrderNotFound"),
            not null when code.StartsWith("momo_", StringComparison.Ordinal) => Text("Deposit_FailureReason_GatewayRejected"),
            "gateway_rejected" => Text("Deposit_FailureReason_GatewayRejected"),
            _ => Text("Deposit_FailureReason_Generic")
        };
    }

    public static bool IsDefinitivePreCreationRejection(DepositApiException exception)
    {
        var code = exception.ErrorCode?.Trim().ToLowerInvariant();
        return exception.StatusCode switch
        {
            HttpStatusCode.BadRequest => true,
            HttpStatusCode.Forbidden => true,
            HttpStatusCode.NotFound => true,
            HttpStatusCode.Conflict => code is "room_unavailable"
                or "room_deposit_capacity_reached"
                or "active_deposit_already_exists"
                or "idempotency_key_conflict",
            HttpStatusCode.ServiceUnavailable => code is "deposit_payment_disabled"
                or "payment_gateway_not_configured"
                or "sandbox_endpoint_violation",
            _ => false
        };
    }

    private static string Text(string key) => LocalizationResourceManager.Instance[key];

    private static string Format(string key, params object[] args)
    {
        var template = Text(key);
        try
        {
            return string.Format(LocalizationResourceManager.Instance.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
