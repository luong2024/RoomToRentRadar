using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface IGetPushDeviceOwnershipVersionUseCase
{
    Task<PushDeviceOwnershipVersionDto> ExecuteAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default);
}

public interface IRegisterPushDeviceUseCase
{
    Task<PushDeviceDto> ExecuteAsync(
        Guid userId,
        RegisterPushDeviceCommand command,
        CancellationToken cancellationToken = default);
}

public interface IUnregisterPushDeviceUseCase
{
    Task ExecuteAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default);
}

public interface IGetNotificationSettingsUseCase
{
    Task<UserNotificationSettingsDto> ExecuteAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}

public interface IUpdateNotificationSettingsUseCase
{
    Task<UserNotificationSettingsDto> ExecuteAsync(
        Guid userId,
        UpdateNotificationSettingsCommand command,
        CancellationToken cancellationToken = default);
}

public interface IGetMyAlertHistoryUseCase
{
    Task<AlertHistoryListResultDto> ExecuteAsync(
        Guid userId,
        int maxItems = 50,
        CancellationToken cancellationToken = default);
}

public interface IDispatchListingAlertsUseCase
{
    Task<DispatchListingAlertsResultDto> ExecuteAsync(
        Room room,
        CancellationToken cancellationToken = default);

    Task<DispatchListingAlertsResultDto> ExecuteByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Recovers and dispatches quota-consumed alert records independent of room lookback windows
    /// (Pending, expired Dispatching lease, retryable transient Failed, or Simulated on real providers).
    /// </summary>
    Task<int> RecoverPendingAlertsAsync(
        int maxBatchSize = 50,
        CancellationToken cancellationToken = default);
}
