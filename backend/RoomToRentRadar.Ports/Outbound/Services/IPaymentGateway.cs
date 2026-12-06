namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPaymentGateway : IPaymentCheckoutGateway, IPaymentIpnVerifier, IPaymentStatusReader
{
}
