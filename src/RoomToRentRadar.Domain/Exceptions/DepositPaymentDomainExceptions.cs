namespace RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Base domain exception for deposit payment rule violations (US21).
/// </summary>
public abstract class DepositPaymentDomainException : DomainException
{
    public string Code { get; }

    public string? FieldName { get; }

    protected DepositPaymentDomainException(string code, string message, string? fieldName = null)
        : base(message)
    {
        Code = code;
        FieldName = fieldName;
    }

    protected DepositPaymentDomainException(string code, string message, Exception innerException, string? fieldName = null)
        : base(message, innerException)
    {
        Code = code;
        FieldName = fieldName;
    }
}

public sealed class InvalidDepositTransactionException : DepositPaymentDomainException
{
    public InvalidDepositTransactionException(string code, string message, string? fieldName = null)
        : base(code, message, fieldName)
    {
    }
}

public sealed class InvalidDepositStateTransitionException : DepositPaymentDomainException
{
    public InvalidDepositStateTransitionException(string message)
        : base("invalid_deposit_state_transition", message)
    {
    }
}

public sealed class DepositAmountMismatchException : DepositPaymentDomainException
{
    public DepositAmountMismatchException(string message)
        : base("deposit_amount_mismatch", message)
    {
    }
}

public sealed class DepositAccessDeniedException : DepositPaymentDomainException
{
    public DepositAccessDeniedException(string message)
        : base("deposit_access_denied", message)
    {
    }
}
