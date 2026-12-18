namespace RoomToRentRadar.Application.Exceptions;

/// <summary>
/// Application-level exception for deposit payment workflow, authorization, concurrency, and gateway errors (US21).
/// </summary>
public abstract class DepositPaymentApplicationException : Exception
{
    public string Code { get; }

    public string? FieldName { get; }

    protected DepositPaymentApplicationException(string code, string message, string? fieldName = null)
        : base(message)
    {
        Code = code;
        FieldName = fieldName;
    }

    protected DepositPaymentApplicationException(string code, string message, Exception innerException, string? fieldName = null)
        : base(message, innerException)
    {
        Code = code;
        FieldName = fieldName;
    }
}

public sealed class DepositValidationException : DepositPaymentApplicationException
{
    public DepositValidationException(string code, string message, string? fieldName = null)
        : base(code, message, fieldName)
    {
    }
}

public sealed class DepositConflictException : DepositPaymentApplicationException
{
    public int? RetryAfterSeconds { get; }

    public DepositConflictException(string code, string message, int? retryAfterSeconds = null)
        : base(code, message)
    {
        RetryAfterSeconds = retryAfterSeconds;
    }
}

public sealed class DepositNotFoundException : DepositPaymentApplicationException
{
    public DepositNotFoundException(string message)
        : base("deposit_not_found", message)
    {
    }
}

public sealed class DepositWebhookVerificationException : DepositPaymentApplicationException
{
    public int StatusCode { get; }

    public DepositWebhookVerificationException(int statusCode, string code, string message)
        : base(code, message)
    {
        StatusCode = statusCode;
    }
}

public sealed class DepositGatewayUnavailableException : DepositPaymentApplicationException
{
    public bool IsTimeout { get; }
    public Guid? TransactionId { get; }
    public string? TransactionCode { get; }

    public DepositGatewayUnavailableException(
        string code,
        string message,
        bool isTimeout = false,
        Guid? transactionId = null,
        string? transactionCode = null,
        Exception? innerException = null)
        : base(code, message, innerException ?? new InvalidOperationException(message))
    {
        IsTimeout = isTimeout;
        TransactionId = transactionId;
        TransactionCode = transactionCode;
    }
}
