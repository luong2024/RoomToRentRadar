using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;

namespace RoomToRentRadar.Application.Mappers;

internal static class NotificationMapper
{
    public static NotificationDto ToDto(Notification entity) =>
        new(
            entity.Id,
            entity.Type,
            entity.Title,
            entity.Body,
            entity.TargetType,
            entity.TargetId,
            entity.IsRead,
            entity.CreatedAtUtc);
}
