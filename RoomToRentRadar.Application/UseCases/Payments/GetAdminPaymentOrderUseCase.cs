using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: getAdminPaymentOrder</c> (UC-57, BR-PAY-15): Admin detail projection with attempts,
/// zero-PII webhook evidence and the aggregate version used for the strong ETag.
/// </summary>
public sealed class GetAdminPaymentOrderUseCase : IGetAdminPaymentOrderUseCase
{
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;

    public GetAdminPaymentOrderUseCase(
        IPaymentOrderRepository paymentOrderRepository,
        IPaymentWebhookEventRepository paymentWebhookEventRepository)
    {
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(paymentWebhookEventRepository);

        _paymentOrderRepository = paymentOrderRepository;
        _paymentWebhookEventRepository = paymentWebhookEventRepository;
    }

    public async Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(
        GetAdminPaymentOrderQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var paymentOrderId = query.PaymentOrderId?.Trim();
        if (string.IsNullOrEmpty(paymentOrderId))
        {
            throw new DomainValidationException("Payment order id is required.", ProblemCodes.ValidationFailed);
        }

        var order = await _paymentOrderRepository
            .GetByIdAsync(paymentOrderId, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

        var webhookEvents = await _paymentWebhookEventRepository
            .ListByOrderIdAsync(order.Id, ct)
            .ConfigureAwait(false);

        return new VersionedPaymentResult<AdminPaymentOrderDetailDto>(
            PaymentMapper.ToAdminDetail(order, webhookEvents),
            order.Version);
    }
}
