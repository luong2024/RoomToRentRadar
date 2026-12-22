using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

public sealed class DepositLookupUseCase(IDepositTransactionRepository repository) : IDepositLookupUseCase
{
    public async Task<DepositNotificationPage> GetNotificationsAsync(
        Guid recipientId, int pageSize, string? before, CancellationToken cancellationToken = default)
    {
        if (recipientId == Guid.Empty)
        {
            throw new DepositAccessDeniedException("Authenticated recipient identifier is required.");
        }

        if (pageSize is < 1 or > 100)
        {
            throw new DepositValidationException("invalid_page_size", "Page size must be between 1 and 100.", "pageSize");
        }

        if (before is not null && !DepositSettlementNotification.IsValidCursor(before))
        {
            throw new DepositValidationException("invalid_notification_cursor", "Invalid notification cursor.", "before");
        }

        var results = await repository.ListNotificationsAsync(recipientId, pageSize + 1, before, cancellationToken);
        var items = results.Take(pageSize).ToArray();
        return new DepositNotificationPage(items, results.Count > pageSize ? items[^1].OrderKey : null);
    }

    public async Task<DepositHistoryPage> GetHistoryAsync(
        Guid studentId, int pageSize, DateTimeOffset? beforeCreatedAtUtc,
        Guid? beforeTransactionId, CancellationToken cancellationToken = default)
    {
        EnsureStudent(studentId);
        if (pageSize is < 1 or > 100)
        {
            throw new DepositValidationException("invalid_page_size", "Page size must be between 1 and 100.", "pageSize");
        }

        if (beforeCreatedAtUtc.HasValue != beforeTransactionId.HasValue || beforeTransactionId == Guid.Empty)
        {
            throw new DepositValidationException("invalid_history_cursor",
                "Supply both a creation time and a valid transaction ID to continue the history.", "beforeTransactionId");
        }

        var before = beforeCreatedAtUtc is { } createdAt && beforeTransactionId is { } transactionId
            ? new DepositHistoryCursor(createdAt.ToUniversalTime(), transactionId)
            : null;
        var transactions = await repository.ListStudentHistoryAsync(studentId, pageSize + 1, before, cancellationToken);
        var items = transactions.Take(pageSize).Select(transaction => transaction.ToDto()).ToArray();
        var nextCursor = transactions.Count > pageSize
            ? new DepositHistoryCursor(items[^1].CreatedAtUtc, items[^1].TransactionId)
            : null;

        return new DepositHistoryPage(items, nextCursor);
    }

    public async Task<DepositTransactionDto?> GetActiveAsync(
        Guid studentId, string? roomId, CancellationToken cancellationToken = default)
    {
        EnsureStudent(studentId);
        var normalizedRoomId = DepositTransaction.ValidateRoomId(roomId);
        var transaction = await repository.GetActiveForStudentAndRoomAsync(studentId, normalizedRoomId, cancellationToken);
        return transaction?.ToDto();
    }

    private static void EnsureStudent(Guid studentId)
    {
        if (studentId == Guid.Empty)
        {
            throw new DepositAccessDeniedException("Authenticated student identifier is required.");
        }
    }
}
