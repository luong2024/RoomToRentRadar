using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class RegisterPushDeviceUseCase : IRegisterPushDeviceUseCase
{
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly TimeProvider _timeProvider;

    public RegisterPushDeviceUseCase(
        IPushDeviceRepository deviceRepository,
        TimeProvider? timeProvider = null)
    {
        _deviceRepository = deviceRepository ?? throw new ArgumentNullException(nameof(deviceRepository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PushDeviceDto> ExecuteAsync(
        Guid userId,
        RegisterPushDeviceCommand command,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "A valid authenticated user is required.");
        }

        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Token))
        {
            throw new RequestValidationException("token", "Push device token is required.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var trimmedToken = command.Token.Trim();

        // Enforce single-account ownership per device token to prevent cross-account notification leakage (P1).
        await _deviceRepository.DeactivateTokenForOtherUsersAsync(trimmedToken, userId, nowUtc, cancellationToken);

        var existing = await _deviceRepository.GetByTokenAsync(userId, trimmedToken, cancellationToken);

        PushDeviceRegistration registration;
        if (existing is not null)
        {
            existing.Refresh(command.Platform, command.DeviceName, nowUtc);
            registration = existing;
        }
        else
        {
            registration = PushDeviceRegistration.Create(
                userId: userId,
                token: command.Token,
                platform: command.Platform,
                deviceName: command.DeviceName,
                nowUtc: nowUtc);
        }

        var saved = await _deviceRepository.UpsertAsync(registration, cancellationToken);
        return new PushDeviceDto(
            saved.Id,
            saved.Platform,
            saved.DeviceName,
            saved.IsActive,
            saved.UpdatedAtUtc);
    }
}
