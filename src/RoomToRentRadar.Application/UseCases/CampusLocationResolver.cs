using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases;

public sealed class CampusLocationResolver
{
    private readonly ICampusRepository? _campusRepository;

    public CampusLocationResolver(ICampusRepository? campusRepository = null)
    {
        _campusRepository = campusRepository;
    }

    public async Task<SearchRoomsQuery> ResolveAsync(SearchRoomsQuery query, CancellationToken cancellationToken = default)
    {
        if (query.CampusId is null || _campusRepository is null)
        {
            return query;
        }

        // A supplied campus must exist even when explicit coordinates take precedence.
        var campus = await _campusRepository.GetByIdAsync(query.CampusId, cancellationToken)
            ?? throw new CampusNotFoundException(query.CampusId);

        if (!query.Latitude.HasValue && !query.Longitude.HasValue)
        {
            return query with
            {
                Latitude = campus.Location.Latitude,
                Longitude = campus.Location.Longitude
            };
        }

        return query;
    }
}
