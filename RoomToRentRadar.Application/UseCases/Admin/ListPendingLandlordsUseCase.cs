using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: listPendingLandlords</c> (UC-40, BR-ADM-01).
/// Returns Landlords awaiting verification, oldest first.
/// </summary>
public sealed class ListPendingLandlordsUseCase : IListPendingLandlordsUseCase
{
    private readonly IAdminUserQueryRepository _queryRepository;

    public ListPendingLandlordsUseCase(IAdminUserQueryRepository queryRepository)
    {
        ArgumentNullException.ThrowIfNull(queryRepository);
        _queryRepository = queryRepository;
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

        var page = await _queryRepository
            .ListPendingLandlordsAsync(query.PageNumber, query.PageSize, ct)
            .ConfigureAwait(false);

        var items = page.Items
            .Select(AdminUserMapper.ToPendingLandlordDto)
            .ToList();

        return new PagedResult<PendingLandlordDto>(
            items,
            page.TotalCount,
            page.PageNumber,
            page.PageSize);
    }
}
