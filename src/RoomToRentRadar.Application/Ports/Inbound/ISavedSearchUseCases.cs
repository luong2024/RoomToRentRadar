using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Inbound;

public interface ICreateSavedSearchUseCase
{
    Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        CreateSavedSearchCommand command,
        CancellationToken cancellationToken = default);
}

public interface IGetMySavedSearchesUseCase
{
    Task<SavedSearchListResultDto> ExecuteAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}

public interface IGetSavedSearchByIdUseCase
{
    Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}

public interface IUpdateSavedSearchUseCase
{
    Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        UpdateSavedSearchCommand command,
        CancellationToken cancellationToken = default);
}

public interface IUpdateSavedSearchAlertRuleUseCase
{
    Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        UpdateSavedSearchAlertRuleCommand command,
        CancellationToken cancellationToken = default);
}

public interface IDeleteSavedSearchUseCase
{
    Task ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}

public interface IEvaluateListingAlertsUseCase
{
    Task<EvaluateListingAlertsResultDto> ExecuteAsync(
        Room room,
        CancellationToken cancellationToken = default);

    Task<EvaluateListingAlertsResultDto> ExecuteByRoomIdAsync(
        string roomId,
        CancellationToken cancellationToken = default);
}
