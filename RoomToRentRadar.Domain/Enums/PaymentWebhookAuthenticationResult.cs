namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-09: outcome of the IPN <c>X-Secret-Key</c> authentication check.</summary>
public enum PaymentWebhookAuthenticationResult
{
    Accepted = 1,
    Rejected = 2
}
