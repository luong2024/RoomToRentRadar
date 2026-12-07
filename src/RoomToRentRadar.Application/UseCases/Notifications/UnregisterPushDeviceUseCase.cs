using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class UnregisterPushDeviceUseCase : IUnregisterPushDeviceUseCase
{
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly TimeProvider _timeProvider;

    public UnregisterPushDeviceUseCase(
        IPushDeviceRepository deviceRepository,
        TimeProvider? timeProvider = null)
    {
        _deviceRepository = deviceRepository ?? throw new ArgumentNullException(nameof(deviceRepository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task ExecuteAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "A valid authenticated user is required.");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new RequestValidationException("token", "Push device token is required.");
        }

        await _deviceRepository.DeactivateByTokenAsync(userId, token.Trim(), _timeProvider.GetUtcNow(), cancellationToken);
    }
}
