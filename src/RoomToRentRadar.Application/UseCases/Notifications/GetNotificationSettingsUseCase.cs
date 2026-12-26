using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class GetNotificationSettingsUseCase : IGetNotificationSettingsUseCase
{
    private readonly IUserNotificationSettingsRepository _settingsRepository;
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly TimeProvider _timeProvider;

    public GetNotificationSettingsUseCase(
        IUserNotificationSettingsRepository settingsRepository,
        IPushDeviceRepository deviceRepository,
        TimeProvider? timeProvider = null)
    {
        _settingsRepository = settingsRepository ?? throw new ArgumentNullException(nameof(settingsRepository));
        _deviceRepository = deviceRepository ?? throw new ArgumentNullException(nameof(deviceRepository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<UserNotificationSettingsDto> ExecuteAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "A valid authenticated user is required.");
        }

        var settings = await _settingsRepository.GetByUserIdAsync(userId, cancellationToken)
            ?? UserNotificationSettings.CreateDefault(userId, _timeProvider.GetUtcNow());
        var activeDevices = await _deviceRepository.GetByUserIdAsync(userId, activeOnly: true, cancellationToken);

        return new UserNotificationSettingsDto(
            PushEnabled: settings.PushEnabled,
            ActiveDeviceCount: activeDevices.Count,
            UpdatedAtUtc: settings.UpdatedAtUtc);
    }
}
