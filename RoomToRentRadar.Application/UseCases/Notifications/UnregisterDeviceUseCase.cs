using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class UnregisterDeviceUseCase : IUnregisterDeviceUseCase
{
    private readonly IDeviceRegistrationRepository _repository;

    public UnregisterDeviceUseCase(IDeviceRegistrationRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task ExecuteAsync(string userId, string installationId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        if (!Guid.TryParse(installationId, out var parsedInstallationId) || parsedInstallationId == Guid.Empty)
        {
            throw new DomainValidationException("InstallationId must be a valid non-empty UUID.", ProblemCodes.ValidationFailed);
        }

        await _repository.DeleteOwnedAsync(parsedInstallationId, userId, ct).ConfigureAwait(false);
    }
}
