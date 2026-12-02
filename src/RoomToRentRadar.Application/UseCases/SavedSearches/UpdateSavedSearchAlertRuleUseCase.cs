using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.SavedSearches;

public sealed class UpdateSavedSearchAlertRuleUseCase : IUpdateSavedSearchAlertRuleUseCase
{
    private readonly ISavedSearchRepository _repository;
    private readonly TimeProvider _timeProvider;

    public UpdateSavedSearchAlertRuleUseCase(
        ISavedSearchRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SavedSearchDto> ExecuteAsync(
        Guid userId,
        Guid savedSearchId,
        UpdateSavedSearchAlertRuleCommand command,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier cannot be empty.");
        }

        if (savedSearchId == Guid.Empty)
        {
            throw new RequestValidationException("savedSearchId", "Saved search identifier cannot be empty.");
        }

        if (command is null || (command.Status is null && command.DailyLimit is null))
        {
            throw new RequestValidationException("alertRule", "At least one alert rule field (status or dailyLimit) must be provided.");
        }

        var existing = await _repository.GetByIdAsync(userId, savedSearchId, cancellationToken);
        if (existing is null)
        {
            throw new SavedSearchNotFoundException(savedSearchId);
        }

        var nowUtc = _timeProvider.GetUtcNow();

        try
        {
            if (command.Status is { } targetStatus)
            {
                switch (targetStatus)
                {
                    case SavedSearchAlertStatus.Active:
                        if (existing.AlertRule.Status == SavedSearchAlertStatus.Paused)
                        {
                            existing.ResumeAlerts(nowUtc);
                            if (command.DailyLimit is { } resumeLimit)
                            {
                                existing.UpdateDailyLimit(resumeLimit, nowUtc);
                            }
                        }
                        else
                        {
                            existing.EnableAlerts(nowUtc, command.DailyLimit);
                        }
                        break;

                    case SavedSearchAlertStatus.Paused:
                        existing.PauseAlerts(nowUtc);
                        if (command.DailyLimit is { } pauseLimit)
                        {
                            existing.UpdateDailyLimit(pauseLimit, nowUtc);
                        }
                        break;

                    case SavedSearchAlertStatus.Disabled:
                        existing.DisableAlerts(nowUtc);
                        if (command.DailyLimit is { } disableLimit)
                        {
                            existing.UpdateDailyLimit(disableLimit, nowUtc);
                        }
                        break;

                    default:
                        throw new InvalidSavedSearchException($"Alert status '{targetStatus}' is not supported.");
                }
            }
            else if (command.DailyLimit is { } dailyLimit)
            {
                existing.UpdateDailyLimit(dailyLimit, nowUtc);
            }
        }
        catch (InvalidSavedSearchException ex)
        {
            throw new RequestValidationException("alertRule", ex.Message);
        }

        var updated = await _repository.UpdateAsync(existing, cancellationToken);
        return SavedSearchMapper.ToDto(updated, nowUtc);
    }
}
