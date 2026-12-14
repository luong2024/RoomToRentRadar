using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: getAdminCampus</c> (US21 AC2, BR-ADM-06).
/// </summary>
public sealed class GetAdminCampusUseCase : IGetAdminCampusUseCase
{
    private readonly ICampusRepository _campusRepository;

    public GetAdminCampusUseCase(ICampusRepository campusRepository)
    {
        ArgumentNullException.ThrowIfNull(campusRepository);
        _campusRepository = campusRepository;
    }

    public async Task<AdminCampusDto> ExecuteAsync(string campusId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            throw new DomainValidationException("Campus ID is required.", ProblemCodes.ValidationFailed);
        }

        var campus = await _campusRepository.GetByIdAsync(campusId.Trim(), ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException($"Campus '{campusId.Trim()}' was not found.", ProblemCodes.NotFound);

        return ListAdminCampusesUseCase.MapToDto(campus);
    }
}
