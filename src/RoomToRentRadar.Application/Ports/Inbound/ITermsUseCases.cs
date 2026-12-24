using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface IGetCurrentTermsUseCase
{
    CurrentLegalDocumentsDto Execute();
}

public interface IGetMyTermsStatusUseCase
{
    Task<TermsStatusResult> ExecuteAsync(Guid userId, CancellationToken cancellationToken = default);
}

public interface IAcceptTermsUseCase
{
    Task<AcceptTermsResult> ExecuteAsync(AcceptTermsCommand command, CancellationToken cancellationToken = default);
}
