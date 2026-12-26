using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class UpdateNotificationSettingsUseCase : IUpdateNotificationSettingsUseCase
{
    private readonly IUserNotificationSettingsRepository _settingsRepository;
    private readonly IPushDeviceRepository _deviceRepository;
    private readonly TimeProvider _timeProvider;

    public UpdateNotificationSettingsUseCase(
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
        UpdateNotificationSettingsCommand command,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "A valid authenticated user is required.");
        }

        ArgumentNullException.ThrowIfNull(command);

        var nowUtc = _timeProvider.GetUtcNow();
        var settings = await _settingsRepository.GetByUserIdAsync(userId, cancellationToken)
            ?? UserNotificationSettings.CreateDefault(userId, nowUtc);

        settings.SetPushEnabled(command.PushEnabled, nowUtc);
        var saved = await _settingsRepository.UpsertAsync(settings, cancellationToken);
        var activeDevices = await _deviceRepository.GetByUserIdAsync(userId, activeOnly: true, cancellationToken);

        return new UserNotificationSettingsDto(
            PushEnabled: saved.PushEnabled,
            ActiveDeviceCount: activeDevices.Count,
            UpdatedAtUtc: saved.UpdatedAtUtc);
    }
}
