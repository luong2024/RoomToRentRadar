using System.Text.Json;
using RoomToRentRadar.Application.Localization;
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
/// <c>operationId: rejectLandlord</c> (UC-40, BR-ADM-01, BR-ADM-04, ADR-012):
/// enforces strong <c>If-Match</c> (428/412), validates required reason, transitions Pending Landlord → Rejected,
/// persists with optimistic concurrency (409), writes a resilient audit log and notifies the landlord.
/// </summary>
public sealed class RejectLandlordUseCase : IRejectLandlordUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IClock _clock;

    public RejectLandlordUseCase(
        IUserRepository userRepository,
        IAuditLogRepository auditLogRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRepository,
        IPushNotificationPort pushPort,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRepository);
        ArgumentNullException.ThrowIfNull(pushPort);
        ArgumentNullException.ThrowIfNull(clock);

        _userRepository = userRepository;
        _auditLogRepository = auditLogRepository;
        _notificationRepository = notificationRepository;
        _deviceRepository = deviceRepository;
        _pushPort = pushPort;
        _clock = clock;
    }

    public async Task<AdminUserDetailDto> ExecuteAsync(
        RejectLandlordCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.AdminUserId))
        {
            throw new DomainValidationException("Admin user ID is required.", ProblemCodes.ValidationFailed);
        }

        if (string.IsNullOrWhiteSpace(command.LandlordUserId))
        {
            throw new DomainValidationException("Landlord user ID is required.", ProblemCodes.ValidationFailed);
        }

        if (command.Request is null || string.IsNullOrWhiteSpace(command.Request.Reason))
        {
            throw new DomainValidationException("Rejection reason is required.", ProblemCodes.ValidationFailed);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);
        var now = _clock.UtcNow;

        var landlord = await _userRepository
            .GetByIdAsync(command.LandlordUserId, ct)
            .ConfigureAwait(false)
            ?? throw new UserNotFoundException(command.LandlordUserId);

        if (landlord.Version != expectedVersion)
        {
            throw new EtagMismatchException(
                $"If-Match '\"{expectedVersion}\"' does not match the current user version {landlord.Version}.");
        }

        landlord.RejectLandlord(command.Request.Reason, now);
        await _userRepository.UpdateAsync(landlord, ct).ConfigureAwait(false);

        var detailsJson = JsonSerializer.Serialize(new
        {
            adminUserId = command.AdminUserId,
            landlordUserId = landlord.Id,
            reason = landlord.LandlordRejectionReason
        });

        await AdminUserAuditWriter.WriteAsync(
            _auditLogRepository,
            action: "LANDLORD_REJECTED",
            adminUserId: command.AdminUserId,
            targetUserId: landlord.Id,
            utcNow: now,
            detailsJson: detailsJson,
            ct: ct).ConfigureAwait(false);

        var (title, body) = NotificationTextLocalizer.FormatLandlordRejected(
            landlord.PreferredLanguage,
            landlord.LandlordRejectionReason!);

        await AdminUserNotificationDispatcher.DispatchAsync(
            _notificationRepository,
            _deviceRepository,
            _pushPort,
            recipientUserId: landlord.Id,
            type: NotificationType.LandlordRejected,
            title: title,
            body: body,
            utcNow: now,
            ct: ct).ConfigureAwait(false);

        return AdminUserMapper.ToDetailDto(landlord, now);
    }
}
