using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;

public sealed record RegisterPushDeviceRequest(
    string Token,
    PushPlatform Platform,
    string? DeviceName = null,
    long? ExpectedOwnershipVersion = null);

public sealed record UnregisterPushDeviceRequest(
    string Token);

public sealed record UpdateNotificationSettingsRequest(
    bool PushEnabled);
