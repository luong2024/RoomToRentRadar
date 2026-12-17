using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="IAdminPaymentGateway"/> for Debug builds (<c>UseMocks = true</c>).
/// Exposes one <see cref="PaymentOrderStatus.RequiresReview"/> order that Admins can inspect and resolve
/// (US15, ADR-016, UC-57, BR-PAY-14/15).
/// </summary>
public sealed class MockAdminPaymentGateway : IAdminPaymentGateway
{
    public const string SamplePaymentOrderId = "a1b2c3d4e5f60718293a4b5c6d7e8f90";
    public const string SamplePayerUserId = "c0ffee11d2e3f4a5b6c7d8e9f0a1b2c3";
    public const string SampleRoomId = "b0c1d2e3f4a5968778695a4b3c2d1e0f";

    private const string SampleAttemptId = "d1e2f3a4b5c60718293a4b5c6d7e8f90";
    private const string ReviewerUserId = "mock-admin";
    private const int OfflineNoteMinLength = 5;
    private const int ReviewNoteMaxLength = 500;
    private static readonly DateTime SampleCreatedAtUtc = new(2026, 1, 15, 9, 0, 0, DateTimeKind.Utc);

    private readonly Lock _gate = new();
    private AdminPaymentOrderDetailDto _order;

    public MockAdminPaymentGateway()
    {
        _order = CreateSampleOrder();
    }

    public Task<PagedResult<AdminPaymentOrderSummaryDto>> ListAdminPaymentOrdersAsync(
        PaymentOrderStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw Validation("Invalid payment order status filter.");
        }

        lock (_gate)
        {
            var all = status.HasValue && _order.Status != status.Value
                ? Array.Empty<AdminPaymentOrderSummaryDto>()
                : new[] { ToSummary(_order) };
            var pageItems = all
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToArray();
            return Task.FromResult(new PagedResult<AdminPaymentOrderSummaryDto>(
                pageItems,
                all.Length,
                pageNumber,
                pageSize));
        }
    }

    public Task<AdminPaymentOrderDetailDto> GetAdminPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        lock (_gate)
        {
            return Task.FromResult(SnapshotOrThrow(paymentOrderId));
        }
    }

    public Task<AdminPaymentOrderDetailDto> ResolvePaymentOrderReviewAsync(
        string paymentOrderId,
        ResolvePaymentReviewRequest request,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);
        ArgumentNullException.ThrowIfNull(request);

        if (!Enum.IsDefined(request.Action))
        {
            throw Validation("Unsupported payment review resolution action.");
        }

        lock (_gate)
        {
            var order = SnapshotOrThrow(paymentOrderId);
            if ((order.EtagVersion ?? 1) != expectedVersion)
            {
                throw new ApiException(
                    "Payment order version does not match.",
                    HttpStatusCode.PreconditionFailed,
                    ProblemCodes.EtagMismatch);
            }

            if (order.Status != PaymentOrderStatus.RequiresReview)
            {
                throw new ApiException(
                    "Payment order is not awaiting review.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.PaymentInvalidState);
            }

            _order = ApplyResolution(order, request, DateTime.UtcNow);
            return Task.FromResult(_order);
        }
    }

    private AdminPaymentOrderDetailDto SnapshotOrThrow(string paymentOrderId)
    {
        var normalizedId = paymentOrderId.Trim();
        return string.Equals(_order.PaymentOrderId, normalizedId, StringComparison.Ordinal)
            ? _order
            : throw new ApiException(
                "Payment order was not found.",
                HttpStatusCode.NotFound,
                ProblemCodes.NotFound);
    }

    private static AdminPaymentOrderDetailDto ApplyResolution(
        AdminPaymentOrderDetailDto order,
        ResolvePaymentReviewRequest request,
        DateTime now)
    {
        var nextVersion = (order.EtagVersion ?? 1) + 1;
        if (request.Action == PaymentReviewResolutionAction.ResolveOffline)
        {
            var trimmedNote = request.Note?.Trim();
            if (trimmedNote is null ||
                trimmedNote.Length < OfflineNoteMinLength ||
                trimmedNote.Length > ReviewNoteMaxLength)
            {
                throw Validation(
                    $"ResolveOffline note must be {OfflineNoteMinLength}..{ReviewNoteMaxLength} characters after trim.");
            }

            return order with
            {
                Status = PaymentOrderStatus.ResolvedOffline,
                UpdatedAtUtc = now,
                ReviewedByUserId = ReviewerUserId,
                ReviewedAtUtc = now,
                ReviewResolutionNote = trimmedNote,
                EtagVersion = nextVersion
            };
        }

        var normalizedNote = NormalizeOptionalReviewNote(request.Note);
        var attempts = order.Attempts
            .Select(attempt => attempt with
            {
                Status = PaymentAttemptStatus.Succeeded,
                CompletedAtUtc = attempt.CompletedAtUtc ?? now
            })
            .ToArray();
        return order with
        {
            Status = PaymentOrderStatus.Succeeded,
            UpdatedAtUtc = now,
            SucceededAtUtc = now,
            ReviewedByUserId = ReviewerUserId,
            ReviewedAtUtc = now,
            ReviewResolutionNote = normalizedNote,
            Attempts = attempts,
            EtagVersion = nextVersion
        };
    }

    private static string? NormalizeOptionalReviewNote(string? note)
    {
        var trimmed = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmed is not null && trimmed.Length > ReviewNoteMaxLength)
        {
            throw Validation($"Review note must not exceed {ReviewNoteMaxLength} characters.");
        }

        return trimmed;
    }

    private static AdminPaymentOrderDetailDto CreateSampleOrder() =>
        new(
            PaymentOrderId: SamplePaymentOrderId,
            PayerUserId: SamplePayerUserId,
            RoomId: SampleRoomId,
            PurposeType: PaymentPurposeType.RoomDeposit,
            AmountVnd: 500_000,
            Currency: PaymentCurrency.VND,
            Provider: PaymentProvider.Mock,
            Status: PaymentOrderStatus.RequiresReview,
            AttemptCount: 1,
            CreatedAtUtc: SampleCreatedAtUtc,
            UpdatedAtUtc: SampleCreatedAtUtc.AddMinutes(1),
            ExpiresAtUtc: SampleCreatedAtUtc.AddMinutes(15),
            SucceededAtUtc: null,
            CancelledAtUtc: null,
            ExpiredAtUtc: null,
            FailedAtUtc: null,
            ReviewReasonCode: PaymentReviewReasonCode.AmountMismatch,
            ReviewedByUserId: null,
            ReviewedAtUtc: null,
            ReviewResolutionNote: null,
            Attempts:
            [
                new AdminPaymentAttemptDto(
                    Id: SampleAttemptId,
                    AttemptNumber: 1,
                    Provider: PaymentProvider.Mock,
                    ProviderOrderRef: $"RTR-{SamplePaymentOrderId[..12]}-A1",
                    ProviderInternalOrderId: null,
                    ProviderTransactionRef: null,
                    Status: PaymentAttemptStatus.Initiated,
                    LaunchedAtUtc: null,
                    CompletedAtUtc: null,
                    FailureCode: null,
                    CreatedAtUtc: SampleCreatedAtUtc)
            ],
            WebhookEvents: [])
        {
            EtagVersion = 1
        };

    private static AdminPaymentOrderSummaryDto ToSummary(AdminPaymentOrderDetailDto order) =>
        new(
            order.PaymentOrderId,
            order.PayerUserId,
            order.RoomId,
            order.PurposeType,
            order.AmountVnd,
            order.Currency,
            order.Provider,
            order.Status,
            order.AttemptCount,
            order.CreatedAtUtc,
            order.ExpiresAtUtc,
            order.SucceededAtUtc,
            order.ReviewReasonCode);

    private static ApiException Validation(string message) =>
        new(message, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
}
