namespace RoomToRentRadar.Domain.Exceptions;

public class AccountLockedException : Exception
{
    public DateTime? LockoutEndUtc { get; }
    public bool IsLockedByAdmin { get; }
    public string? LockReason { get; }

    public AccountLockedException(DateTime lockoutEndUtc)
        : base($"Account is temporarily locked until {lockoutEndUtc:O}.")
    {
        LockoutEndUtc = lockoutEndUtc;
        IsLockedByAdmin = false;
    }

    public AccountLockedException(string? reason = null)
        : base(string.IsNullOrWhiteSpace(reason)
            ? "Account has been locked by an administrator."
            : $"Account has been locked by an administrator. Reason: {reason}")
    {
        LockoutEndUtc = null;
        IsLockedByAdmin = true;
        LockReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }
}