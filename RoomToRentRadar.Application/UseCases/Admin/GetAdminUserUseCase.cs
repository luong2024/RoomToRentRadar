using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: getAdminUser</c> (UC-45). Returns admin-safe user details and version for ETag.
/// </summary>
public sealed class GetAdminUserUseCase : IGetAdminUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IClock _clock;

    public GetAdminUserUseCase(
        IUserRepository userRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _clock = clock;
    }

    public async Task<AdminUserDetailDto> ExecuteAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("User ID is required.", ProblemCodes.ValidationFailed);
        }

        var user = await _userRepository
            .GetByIdAsync(userId, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(userId);

        return AdminUserMapper.ToDetailDto(user, _clock.UtcNow);
    }
}
