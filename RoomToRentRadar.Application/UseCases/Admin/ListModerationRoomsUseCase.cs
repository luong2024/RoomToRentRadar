using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: listModerationRooms</c> (UC-41, BR-LST-04..05). Whitelists the raw queue value
/// (exact lowercase <c>pending</c> / <c>rereview</c>), validates the page window and maps the CQRS
/// read rows to <see cref="ModerationRoomSummaryDto"/> with public cover URLs.
/// </summary>
public sealed class ListModerationRoomsUseCase : IListModerationRoomsUseCase
{
    private readonly IModerationRoomReadRepository _readRepository;
    private readonly IPhotoStoragePort _storage;

    public ListModerationRoomsUseCase(
        IModerationRoomReadRepository readRepository,
        IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(readRepository);
        ArgumentNullException.ThrowIfNull(storage);

        _readRepository = readRepository;
        _storage = storage;
    }

    public async Task<PagedResult<ModerationRoomSummaryDto>> ExecuteAsync(
        ListModerationRoomsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var queue = query.Queue switch
        {
            "pending" => ModerationQueue.Pending,
            "rereview" => ModerationQueue.Rereview,
            _ => throw new DomainValidationException(
                "Queue must be 'pending' or 'rereview'.", ProblemCodes.ValidationFailed)
        };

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
            .ListQueueAsync(queue, query.PageNumber, query.PageSize, ct)
            .ConfigureAwait(false);

        var items = rows.Items
            .Select(row => ModerationRoomMapper.ToSummary(row, _storage))
            .ToList();

        return new PagedResult<ModerationRoomSummaryDto>(
            items,
            rows.TotalCount,
            rows.PageNumber,
            rows.PageSize);
    }
}
