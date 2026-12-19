using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Renders the minimal signed checkout launcher HTML (<c>operationId: launchPaymentCheckout</c>, UC-54, BR-PAY-05).</summary>
public interface IRenderPaymentCheckoutFormUseCase
{
    Task<RenderedCheckoutFormResult> ExecuteAsync(RenderPaymentCheckoutFormQuery query, CancellationToken ct = default);
}
