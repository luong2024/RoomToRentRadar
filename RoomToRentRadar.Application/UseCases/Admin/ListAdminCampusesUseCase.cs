using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: listAdminCampuses</c> (US21 AC2, BR-ADM-06).
/// </summary>
public sealed class ListAdminCampusesUseCase : IListAdminCampusesUseCase
{
    private readonly ICampusRepository _campusRepository;

    public ListAdminCampusesUseCase(ICampusRepository campusRepository)
    {
        ArgumentNullException.ThrowIfNull(campusRepository);
        _campusRepository = campusRepository;
    }

    public async Task<IReadOnlyList<AdminCampusDto>> ExecuteAsync(CancellationToken ct = default)
    {
        var campuses = await _campusRepository.GetAllAsync(ct).ConfigureAwait(false);
        if (campuses.Count == 0)
        {
            return Array.Empty<AdminCampusDto>();
        }

        return campuses
            .OrderByDescending(c => c.IsDefault)
            .ThenBy(c => c.SortOrder)
            .ThenBy(c => c.Id)
            .Select(MapToDto)
            .ToList();
    }

    internal static AdminCampusDto MapToDto(Campus campus) => new(
        Id: campus.Id,
        Name: campus.Name,
        ShortName: campus.ShortName,
        Address: campus.Address,
        Latitude: campus.Latitude,
        Longitude: campus.Longitude,
        IsCoordinatesVerified: campus.IsCoordinatesVerified,
        IsDefault: campus.IsDefault,
        SortOrder: campus.SortOrder,
        UpdatedAtUtc: campus.UpdatedAtUtc,
        Version: campus.Version);
}
