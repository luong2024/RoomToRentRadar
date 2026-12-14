using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Contracts.Responses.Audit;
using RoomToRentRadar.Ports.Inbound.UseCases.Audit;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Audit;

public sealed class GetAuditLogsUseCase : IGetAuditLogsUseCase
{
    public const int MaxPageSize = 200;

    private readonly IAuditLogRepository _repository;

    public GetAuditLogsUseCase(IAuditLogRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<PagedResult<AuditLogDto>> ExecuteAsync(AuditLogQueryRequest request, CancellationToken ct = default)
    {
        var effectiveRequest = request ?? new AuditLogQueryRequest();
        ValidateRequest(effectiveRequest);

        var pagedEntries = await _repository.QueryAsync(effectiveRequest, ct);

        var dtos = pagedEntries.Items.Select(entry => new AuditLogDto(
            Id: entry.Id,
            UserId: entry.UserId,
            UserEmail: entry.UserEmail,
            Role: entry.Role,
            Action: entry.Action,
            EntityType: entry.EntityType,
            EntityId: entry.EntityId,
            DetailsJson: entry.DetailsJson,
            IpAddress: entry.IpAddress,
            UserAgent: entry.UserAgent,
            StatusCode: entry.StatusCode,
            DurationMs: entry.DurationMs,
            IsSuccess: entry.IsSuccess,
            ErrorMessage: entry.ErrorMessage,
            TimestampUtc: entry.TimestampUtc
        )).ToList();

        return new PagedResult<AuditLogDto>(
            dtos,
            pagedEntries.TotalCount,
            pagedEntries.PageNumber,
            pagedEntries.PageSize);
    }

    private static void ValidateRequest(AuditLogQueryRequest request)
    {
        if (request.PageNumber < 1)
        {
            throw new DomainValidationException("pageNumber must be at least 1.", ProblemCodes.ValidationFailed);
        }

        if (request.PageSize < 1 || request.PageSize > MaxPageSize)
        {
            throw new DomainValidationException(
                $"pageSize must be between 1 and {MaxPageSize}.",
                ProblemCodes.ValidationFailed);
        }

        if (request.FromUtc.HasValue && request.ToUtc.HasValue && request.FromUtc.Value > request.ToUtc.Value)
        {
            throw new DomainValidationException(
                "fromUtc must be less than or equal to toUtc.",
                ProblemCodes.ValidationFailed);
        }
    }
}
