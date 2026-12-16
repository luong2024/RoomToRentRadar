using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Retrieves a single deposit transaction while enforcing strict object-level authorization:
/// students see only their own deposits, landlords see only deposits on their owned rooms,
/// and administrators may inspect any deposit for operational support.
/// </summary>
public sealed class GetDepositTransactionUseCase : IGetDepositTransactionUseCase
{
    private readonly IDepositTransactionRepository _repository;

    public GetDepositTransactionUseCase(IDepositTransactionRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public async Task<DepositTransactionDto> ExecuteAsync(
        GetDepositTransactionQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.TransactionId == Guid.Empty)
        {
            throw new DepositValidationException("invalid_transaction_id", "Transaction identifier is required.", "transactionId");
        }

        if (query.ActorUserId == Guid.Empty)
        {
            throw new DepositAccessDeniedException("Authenticated user identifier is required.");
        }

        var transaction = await _repository.GetByIdAsync(query.TransactionId, cancellationToken);
        if (transaction is null)
        {
            throw new DepositNotFoundException($"Deposit transaction '{query.TransactionId}' was not found.");
        }

        var authorized = query.ActorRole switch
        {
            UserRole.Admin => true,
            UserRole.Student => transaction.StudentId == query.ActorUserId,
            UserRole.Landlord => transaction.LandlordId == query.ActorUserId,
            _ => false
        };

        if (!authorized)
        {
            throw new DepositAccessDeniedException("You are not authorized to access this deposit transaction.");
        }

        return transaction.ToDto();
    }
}
