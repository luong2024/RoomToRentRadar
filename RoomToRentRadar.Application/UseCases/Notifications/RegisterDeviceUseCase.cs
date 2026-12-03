using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class RegisterDeviceUseCase : IRegisterDeviceUseCase
{
    private readonly IDeviceRegistrationRepository _repository;
    private readonly IClock _clock;

    public RegisterDeviceUseCase(IDeviceRegistrationRepository repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _clock = clock;
    }

    public async Task ExecuteAsync(
        string userId,
        string installationId,
        RegisterDeviceRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        if (!Guid.TryParse(installationId, out var parsedInstallationId) || parsedInstallationId == Guid.Empty)
        {
            throw new DomainValidationException("InstallationId must be a valid non-empty UUID.", ProblemCodes.ValidationFailed);
        }

        if (request is null)
        {
            throw new DomainValidationException("Request body is required.", ProblemCodes.ValidationFailed);
        }

        var entity = DeviceRegistration.Create(
            parsedInstallationId,
            userId,
            request.PushToken,
            request.Platform,
            _clock.UtcNow);

        await _repository.UpsertAsync(entity, ct).ConfigureAwait(false);
    }
}
