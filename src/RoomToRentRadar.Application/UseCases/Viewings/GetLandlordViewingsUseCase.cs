using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Viewings;

public sealed class GetLandlordViewingsUseCase : IGetLandlordViewingsUseCase
{
    private const int MaxPageSize = 50;
    private readonly IViewingAppointmentRepository _appointmentRepository;

    public GetLandlordViewingsUseCase(IViewingAppointmentRepository appointmentRepository)
    {
        _appointmentRepository = appointmentRepository ?? throw new ArgumentNullException(nameof(appointmentRepository));
    }

    public async Task<PagedResult<ViewingAppointmentDto>> ExecuteAsync(
        GetViewingAppointmentsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.UserId == Guid.Empty)
        {
            throw new ViewingValidationException("UserId is required.");
        }

        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
        {
            throw new ViewingValidationException($"Unsupported viewing status '{query.Status.Value}'.");
        }

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);

        var result = await _appointmentRepository.GetByLandlordIdAsync(
            landlordId: query.UserId,
            status: query.Status,
            page: page,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

        return new PagedResult<ViewingAppointmentDto>(
            Items: result.Items.Select(a => a.ToDto()).ToList(),
            Page: result.Page,
            PageSize: result.PageSize,
            TotalCount: result.TotalCount);
    }
}
