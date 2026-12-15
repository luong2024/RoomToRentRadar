using System.Text.Json;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: updateAdminCampus</c> (US21 AC2, BR-ADM-06, BR-AUD-01, ADR-012):
/// enforces strong <c>If-Match</c> (428/412), validates coordinates and campus fields,
/// persists with optimistic concurrency (409), and writes a resilient post-commit audit log.
/// </summary>
public sealed class UpdateAdminCampusUseCase : IUpdateAdminCampusUseCase
{
    private readonly ICampusRepository _campusRepository;
    private readonly ICampusWriteRepository _campusWriteRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IClock _clock;

    public UpdateAdminCampusUseCase(
        ICampusRepository campusRepository,
        ICampusWriteRepository campusWriteRepository,
        IAuditLogRepository auditLogRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(campusRepository);
        ArgumentNullException.ThrowIfNull(campusWriteRepository);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _campusRepository = campusRepository;
        _campusWriteRepository = campusWriteRepository;
        _auditLogRepository = auditLogRepository;
        _clock = clock;
    }

    public async Task<AdminCampusDto> ExecuteAsync(UpdateAdminCampusCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AdminUserId))
        {
            throw new DomainValidationException("Admin user ID is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.CampusId))
        {
            throw new DomainValidationException("Campus ID is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null)
        {
            throw new DomainValidationException("Request body is required.", ProblemCodes.ValidationFailed);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);
        var campusId = command.CampusId.Trim();

        var campus = await _campusRepository.GetByIdAsync(campusId, ct).ConfigureAwait(false)
            ?? throw new EntityNotFoundException(ProblemCodes.NotFound, $"Campus '{campusId}' was not found.");

        if (campus.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current campus version {campus.Version}.");
        }

        var now = _clock.UtcNow;
        campus.UpdateDetails(
            name: command.Request.Name,
            shortName: command.Request.ShortName,
            address: command.Request.Address,
            latitude: command.Request.Latitude,
            longitude: command.Request.Longitude,
            isCoordinatesVerified: command.Request.IsCoordinatesVerified,
            updatedAtUtc: now);

        await _campusWriteRepository.UpdateAsync(campus, expectedVersion, ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            adminUserId = command.AdminUserId,
            campusId = campus.Id,
            name = campus.Name,
            shortName = campus.ShortName,
            address = campus.Address,
            latitude = campus.Latitude,
            longitude = campus.Longitude,
            isCoordinatesVerified = campus.IsCoordinatesVerified,
            version = campus.Version
        });

        await AdminUserAuditWriter.WriteAsync(
            _auditLogRepository,
            action: "CAMPUS_UPDATED",
            entityType: "Campus",
            adminUserId: command.AdminUserId,
            entityId: campus.Id,
            utcNow: now,
            detailsJson: detailsJson,
            ct: ct).ConfigureAwait(false);

        return ListAdminCampusesUseCase.MapToDto(campus);
    }
}
