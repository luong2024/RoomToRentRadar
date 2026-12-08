using System.Text.Json;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// <c>operationId: lockUser</c> (UC-45, BR-ADM-02, BR-ADM-04, ADR-012):
/// enforces strong <c>If-Match</c> (428/412), forbids self-lock and locking Admin accounts (403),
/// revokes all active refresh tokens, persists with optimistic concurrency (409), and writes a resilient audit log.
/// </summary>
public sealed class LockUserUseCase : ILockUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IClock _clock;

    public LockUserUseCase(
        IUserRepository userRepository,
        IAuditLogRepository auditLogRepository,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _auditLogRepository = auditLogRepository;
        _clock = clock;
    }

    public async Task<AdminUserDetailDto> ExecuteAsync(
        LockUserCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AdminUserId))
        {
            throw new DomainValidationException("Admin user ID is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.TargetUserId))
        {
            throw new DomainValidationException("Target user ID is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null || string.IsNullOrWhiteSpace(command.Request.Reason))
        {
            throw new DomainValidationException("Lock reason is required.", ProblemCodes.ValidationFailed);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);
        var now = _clock.UtcNow;

        var targetUser = await _userRepository
            .GetByIdAsync(command.TargetUserId, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(command.TargetUserId);

        if (targetUser.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current user version {targetUser.Version}.");
        }

        targetUser.LockByAdmin(command.AdminUserId, command.Request.Reason, now);
        await _userRepository.UpdateAsync(targetUser, ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            adminUserId = command.AdminUserId,
            targetUserId = targetUser.Id,
            reason = targetUser.AdminLockReason
        });

        await AdminUserAuditWriter.WriteAsync(
            _auditLogRepository,
            action: "USER_LOCKED",
            adminUserId: command.AdminUserId,
            targetUserId: targetUser.Id,
            utcNow: now,
            detailsJson: detailsJson,
            ct: ct).ConfigureAwait(false);

        return AdminUserMapper.ToDetailDto(targetUser, now);
    }
}
