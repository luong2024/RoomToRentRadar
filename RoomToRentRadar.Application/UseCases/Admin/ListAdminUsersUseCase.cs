using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: listAdminUsers</c> (UC-45, BR-ADM-02..04).
/// Whitelists optional role and status filters and returns paginated user summaries, newest first.
/// </summary>
public sealed class ListAdminUsersUseCase : IListAdminUsersUseCase
{
    private const int MaxSearchLength = 100;

    private static readonly HashSet<string> AllowedStatuses = new(StringComparer.Ordinal)
    {
        "Active",
        "Locked",
        "PendingLandlord",
        "RejectedLandlord"
    };

    private readonly IAdminUserQueryRepository _queryRepository;
    private readonly IClock _clock;

    public ListAdminUsersUseCase(
        IAdminUserQueryRepository queryRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(queryRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _queryRepository = queryRepository;
        _clock = clock;
    }

    public async Task<PagedResult<AdminUserSummaryDto>> ExecuteAsync(
        ListAdminUsersQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.PageNumber < 1)
        {
            throw new DomainValidationException(
                "Page number must be at least 1.", ProblemCodes.ValidationFailed);
        }

        if (query.PageSize is < 1 or > 50)
        {
            throw new DomainValidationException(
                "Page size must be between 1 and 50.", ProblemCodes.ValidationFailed);
        }

        string? normalizedSearch = null;
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            normalizedSearch = query.Search.Trim();
            if (normalizedSearch.Length > MaxSearchLength)
            {
                throw new DomainValidationException(
                    $"Search query must not exceed {MaxSearchLength} characters.", ProblemCodes.ValidationFailed);
            }
        }

        // GUARDRAILS 1.5.1: explicit whitelist for UserRole (no numeric enum parsing).
        UserRole? parsedRole = null;
        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var trimmedRole = query.Role.Trim();
            parsedRole = trimmedRole switch
            {
                nameof(UserRole.Student) => UserRole.Student,
                nameof(UserRole.Landlord) => UserRole.Landlord,
                nameof(UserRole.Admin) => UserRole.Admin,
                _ => throw new DomainValidationException(
                    $"Role '{trimmedRole}' is not supported. Allowed values: Student, Landlord, Admin.",
                    ProblemCodes.ValidationFailed)
            };
        }

        // GUARDRAILS 1.5.1: explicit whitelist for status filter.
        string? normalizedStatus = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var trimmedStatus = query.Status.Trim();
            if (!AllowedStatuses.Contains(trimmedStatus))
            {
                throw new DomainValidationException(
                    $"Status '{trimmedStatus}' is not supported. Allowed values: Active, Locked, PendingLandlord, RejectedLandlord.",
                    ProblemCodes.ValidationFailed);
            }

            normalizedStatus = trimmedStatus;
        }

        var now = _clock.UtcNow;
        var page = await _queryRepository
            .ListUsersAsync(normalizedSearch, parsedRole, normalizedStatus, now, query.PageNumber, query.PageSize, ct)
            .ConfigureAwait(false);

        var items = page.Items
            .Select(user => AdminUserMapper.ToSummaryDto(user, now))
            .ToList();

        return new PagedResult<AdminUserSummaryDto>(
            items,
            page.TotalCount,
            page.PageNumber,
            page.PageSize);
    }
}
