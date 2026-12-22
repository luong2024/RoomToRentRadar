using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IRenderPaymentCheckoutFormUseCase
{
    Task<RenderedCheckoutFormResult> ExecuteAsync(RenderPaymentCheckoutFormQuery query, CancellationToken ct = default);
}
