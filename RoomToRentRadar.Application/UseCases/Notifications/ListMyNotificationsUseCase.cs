using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class ListMyNotificationsUseCase : IListMyNotificationsUseCase
{
    private readonly INotificationRepository _repository;

    public ListMyNotificationsUseCase(INotificationRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<PagedNotifications> ExecuteAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        var page = PageRequest.Validate(pageNumber, pageSize);
        var result = await _repository.ListByUserIdAsync(userId, page.PageNumber, page.PageSize, ct).ConfigureAwait(false);
        var dtos = result.Items.Select(NotificationMapper.ToDto).ToArray();

        return new PagedNotifications(dtos, result.TotalCount, page.PageNumber, page.PageSize, result.UnreadCount);
    }
}
