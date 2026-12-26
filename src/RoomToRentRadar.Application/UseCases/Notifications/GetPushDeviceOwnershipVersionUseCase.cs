using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class GetPushDeviceOwnershipVersionUseCase : IGetPushDeviceOwnershipVersionUseCase
{
    private readonly IPushDeviceRepository _deviceRepository;

    public GetPushDeviceOwnershipVersionUseCase(IPushDeviceRepository deviceRepository)
    {
        _deviceRepository = deviceRepository ?? throw new ArgumentNullException(nameof(deviceRepository));
    }

    public async Task<PushDeviceOwnershipVersionDto> ExecuteAsync(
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

        var version = await _deviceRepository.GetTokenOwnershipVersionAsync(token.Trim(), cancellationToken);
        return new PushDeviceOwnershipVersionDto(version);
    }
}
