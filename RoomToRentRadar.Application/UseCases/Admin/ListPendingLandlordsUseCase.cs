using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: listPendingLandlords</c> (UC-40, BR-AUTH-03). Validates the page window and maps the
/// CQRS read rows to <see cref="PendingLandlordDto"/> without credentials or SSO identifiers.
/// </summary>
public sealed class ListPendingLandlordsUseCase : IListPendingLandlordsUseCase
{
    private readonly IPendingLandlordReadRepository _readRepository;

    public ListPendingLandlordsUseCase(IPendingLandlordReadRepository readRepository)
    {
        ArgumentNullException.ThrowIfNull(readRepository);
        _readRepository = readRepository;
    }

    public async Task<PagedResult<PendingLandlordDto>> ExecuteAsync(
        ListPendingLandlordsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.PageNumber < 1)
        {
            throw new DomainValidationException(
                "Page number must be at least 1.", ProblemCodes.ValidationFailed);
        }

        if (query.PageSize is < 1 or > 50)
        {
            throw new DomainValidationException(
                "Page size must be between 1 and 50.", ProblemCodes.ValidationFailed);
        }

        var rows = await _readRepository
            .ListPendingAsync(query.PageNumber, query.PageSize, ct)
            .ConfigureAwait(false);

        var items = rows.Items
            .Select(row => new PendingLandlordDto(
                row.Id,
                row.FullName,
                row.Email,
                row.PhoneNumber,
                row.CreatedAtUtc))
            .ToList();

        return new PagedResult<PendingLandlordDto>(
            items,
            rows.TotalCount,
            rows.PageNumber,
            rows.PageSize);
    }
}
