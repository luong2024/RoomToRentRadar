namespace RoomToRentRadar.Domain.Enums;

/// <summary>BR-PAY-08: payment provider behind <c>IPaymentProviderPort</c>; Mock is Development/CI only.</summary>
public enum PaymentProvider
{
    SepayGateway = 1,
    Mock = 2
}
