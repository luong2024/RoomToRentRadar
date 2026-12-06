using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPaymentCheckoutGateway
{
    /// <summary>False when the merchant credentials are missing; checkout then reports unavailability.</summary>
    bool IsConfigured { get; }

    /// <summary>Builds the checkout endpoint URI and signed form fields for SePay checkout initialization.</summary>
    PaymentCheckoutPayload BuildCheckout(PaymentRequest request);
}
