using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Inbound.UseCases.Notifications;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Notifications;

public sealed class MarkNotificationsReadUseCase : IMarkNotificationsReadUseCase
{
    public const int MaxBatchSize = 100;

    private readonly INotificationRepository _repository;

    public MarkNotificationsReadUseCase(INotificationRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task ExecuteAsync(string userId, MarkNotificationsReadRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", ProblemCodes.ValidationFailed);
        }

        if (request is null)
        {
            throw new DomainValidationException("Request body is required.", ProblemCodes.ValidationFailed);
        }

        if (request.All)
        {
            await _repository.MarkReadAsync(userId, null, markAll: true, ct).ConfigureAwait(false);
            return;
        }

        if (request.Ids is null || request.Ids.Count == 0 || request.Ids.Count > MaxBatchSize)
        {
            throw new DomainValidationException(
                $"Specify either all = true or between 1 and {MaxBatchSize} notification ids.",
                ProblemCodes.ValidationFailed);
        }

        var normalizedIds = new List<string>(request.Ids.Count);
        foreach (var id in request.Ids)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new DomainValidationException("Notification ids cannot be blank.", ProblemCodes.ValidationFailed);
            }

            normalizedIds.Add(id.Trim());
        }

        await _repository.MarkReadAsync(userId, normalizedIds, markAll: false, ct).ConfigureAwait(false);
    }
}
