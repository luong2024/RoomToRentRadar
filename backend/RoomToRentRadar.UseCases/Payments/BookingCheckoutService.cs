using Microsoft.Extensions.Options;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.UseCases.Payments;

public sealed class BookingCheckoutService(
    IBookingRepository bookingRepository,
    IPaymentRepository paymentRepository,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    IPaymentGateway paymentGateway,
    IOptions<PaymentsOptions> options) : IBookingPaymentsUseCase
{
    public Task<CreateBookingResult> CreateBookingAsync(
        Guid renterId,
        Guid listingId,
        string ipAddress,
        CancellationToken cancellationToken)
        => CreateBookingCoreAsync(renterId, listingId, ipAddress, simulatePayment: false, cancellationToken);

    public Task<CreateBookingResult> CreateDemoBookingAsync(
        Guid renterId,
        Guid listingId,
        CancellationToken cancellationToken)
        => CreateBookingCoreAsync(renterId, listingId, string.Empty, simulatePayment: true, cancellationToken);

    public async Task<CancelDemoBookingResult> CancelDemoBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken)
    {
        var row = await bookingRepository.GetDetailAsync(bookingId, renterId, cancellationToken);
        if (row is null)
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.BookingNotFound);
        }

        var eligibleState = (row.Status == BookingStatus.Deposited && row.PaymentStatus == PaymentStatus.Succeeded)
            || (row.Status == BookingStatus.Cancelled && row.PaymentStatus == PaymentStatus.Refunded);
        if (!eligibleState || row.TxnRef?.StartsWith("demo-", StringComparison.Ordinal) != true)
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.CancellationNotAllowed);
        }

        // Revalidate inside the transaction to handle concurrent cancellations safely.
        if (!await bookingRepository.TryCancelDemoBookingAsync(
            renterId, bookingId, DateTime.UtcNow, cancellationToken))
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.CancellationNotAllowed);
        }

        var booking = await GetBookingAsync(renterId, bookingId, cancellationToken);
        return booking is null
            ? CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.BookingNotFound)
            : CancelDemoBookingResult.Success(booking);
    }

    public async Task<CancelDemoBookingResult> CancelPendingBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken)
    {
        var row = await bookingRepository.GetDetailAsync(bookingId, renterId, cancellationToken);
        if (row is null)
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.BookingNotFound);
        }

        if (row.Status is not (BookingStatus.PendingPayment or BookingStatus.Deposited))
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.CancellationNotAllowed);
        }

        if (!await bookingRepository.TryCancelPendingBookingAsync(
            renterId, bookingId, DateTime.UtcNow, cancellationToken))
        {
            return CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.CancellationNotAllowed);
        }

        var booking = await GetBookingAsync(renterId, bookingId, cancellationToken);
        return booking is null
            ? CancelDemoBookingResult.Failure(CancelDemoBookingOutcome.BookingNotFound)
            : CancelDemoBookingResult.Success(booking);
    }

    public async Task<ResumeBookingCheckoutResult> ResumeCheckoutAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken)
    {
        var row = await bookingRepository.GetDetailAsync(bookingId, renterId, cancellationToken);
        if (row is null)
        {
            return ResumeBookingCheckoutResult.Failure(ResumeBookingCheckoutOutcome.BookingNotFound);
        }

        if (row.Status != BookingStatus.PendingPayment
            || row.PaymentStatus != PaymentStatus.Pending
            || string.IsNullOrWhiteSpace(row.TxnRef))
        {
            return ResumeBookingCheckoutResult.Failure(ResumeBookingCheckoutOutcome.BookingNotPayable);
        }

        if (row.ExpiresAt <= DateTime.UtcNow)
        {
            return ResumeBookingCheckoutResult.Failure(ResumeBookingCheckoutOutcome.BookingExpired);
        }

        if (!paymentGateway.IsConfigured)
        {
            return ResumeBookingCheckoutResult.Failure(ResumeBookingCheckoutOutcome.PaymentUnavailable);
        }

        var payload = paymentGateway.BuildCheckout(new PaymentRequest(
            row.BookingId,
            renterId,
            row.TxnRef,
            row.Amount,
            $"Thanh toan dat coc phong {row.BookingId:N}",
            row.CreatedAt,
            row.ExpiresAt));

        return ResumeBookingCheckoutResult.Success(new DepositCheckoutDto(
            row.BookingId,
            row.PaymentId ?? Guid.Empty,
            row.TxnRef,
            row.Amount,
            row.Currency,
            payload.CheckoutUrl.ToString(),
            row.ExpiresAt,
            row.ListingId,
            row.ListingTitle,
            row.ListingAddress,
            payload.FormFields));
    }

    private async Task<CreateBookingResult> CreateBookingCoreAsync(
        Guid renterId,
        Guid listingId,
        string ipAddress,
        bool simulatePayment,
        CancellationToken cancellationToken)
    {
        var target = await bookingRepository.FindCheckoutTargetAsync(listingId, cancellationToken);
        if (target is null)
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.ListingNotFound);
        }

        if (target.Status != ListingStatus.Published)
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.ListingUnavailable);
        }

        if (target.Deposit <= 0)
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.DepositNotAvailable);
        }

        if (target.OwnerId == renterId)
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.SelfBookingNotAllowed);
        }

        if (await bookingRepository.HasActiveBookingForRenterAsync(listingId, renterId, cancellationToken))
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.ActiveBookingExists);
        }

        if (await bookingRepository.HasActiveBookingAsync(listingId, cancellationToken))
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.ListingAlreadyReserved);
        }

        if (!simulatePayment && !paymentGateway.IsConfigured)
        {
            return CreateBookingResult.Failure(CreateBookingOutcome.PaymentUnavailable);
        }

        var now = DateTime.UtcNow;
        var expiresAt = now.AddMinutes(Math.Max(1, options.Value.HoldMinutes));
        var bookingId = Guid.NewGuid();
        var txnRef = simulatePayment ? $"demo-{CreateTxnRef()}" : CreateTxnRef();
        var booking = new Booking
        {
            Id = bookingId,
            ListingId = listingId,
            RenterId = renterId,
            Amount = target.Deposit,
            Currency = PaymentLimits.Currency,
            Status = simulatePayment ? BookingStatus.Deposited : BookingStatus.PendingPayment,
            DepositedAt = simulatePayment ? now : null,
            CreatedAt = now,
            ExpiresAt = expiresAt
        };
        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            BookingId = bookingId,
            TxnRef = txnRef,
            Amount = target.Deposit,
            Currency = PaymentLimits.Currency,
            Status = simulatePayment ? PaymentStatus.Succeeded : PaymentStatus.Pending,
            ProviderTransactionId = simulatePayment ? txnRef : null,
            CompletedAt = simulatePayment ? now : null,
            CreatedAt = now,
            ExpiresAt = expiresAt
        };

        var paymentUrl = string.Empty;
        IReadOnlyDictionary<string, string>? checkoutFields = null;
        if (!simulatePayment)
        {
            var payload = paymentGateway.BuildCheckout(new PaymentRequest(
                bookingId,
                renterId,
                payment.TxnRef,
                payment.Amount,
                $"Thanh toan dat coc phong {bookingId:N}",
                now,
                expiresAt));
            paymentUrl = payload.CheckoutUrl.ToString();
            checkoutFields = payload.FormFields;
        }

        if (!await bookingRepository.TryCreateAsync(booking, payment, cancellationToken))
        {
            // Lost the race against a concurrent reservation; report which kind.
            return await bookingRepository.HasActiveBookingForRenterAsync(
                listingId,
                renterId,
                cancellationToken)
                ? CreateBookingResult.Failure(CreateBookingOutcome.ActiveBookingExists)
                : CreateBookingResult.Failure(CreateBookingOutcome.ListingAlreadyReserved);
        }

        return CreateBookingResult.Success(new DepositCheckoutDto(
            booking.Id,
            payment.Id,
            payment.TxnRef,
            booking.Amount,
            booking.Currency,
            paymentUrl,
            expiresAt,
            listingId,
            target.Title,
            target.Address,
            checkoutFields));
    }

    public async Task<IReadOnlyList<BookingDetailDto>> GetBookingsAsync(
        Guid renterId,
        CancellationToken cancellationToken)
    {
        var rows = await bookingRepository.GetDetailsForRenterAsync(renterId, cancellationToken);
        return rows.Select(MapDetail).ToArray();
    }

    public async Task<BookingDetailDto?> GetBookingAsync(
        Guid renterId,
        Guid bookingId,
        CancellationToken cancellationToken)
    {
        var row = await bookingRepository.GetDetailAsync(bookingId, renterId, cancellationToken);
        if (row is { Status: BookingStatus.PendingPayment, PaymentStatus: PaymentStatus.Pending, TxnRef: { Length: > 0 } txnRef }
            && !txnRef.StartsWith("demo-", StringComparison.OrdinalIgnoreCase)
            && paymentGateway.IsConfigured)
        {
            var state = await paymentRepository.FindByTxnRefAsync(txnRef, cancellationToken);
            if (state is not null
                && await PaymentSettlement.TryVerifyAndConfirmFromGatewayAsync(
                    state,
                    paymentGateway,
                    paymentRepository,
                    bookingRepository,
                    notificationRepository,
                    unitOfWork,
                    cancellationToken))
            {
                row = await bookingRepository.GetDetailAsync(bookingId, renterId, cancellationToken);
            }
        }

        return row is null ? null : MapDetail(row);
    }

    private static BookingDetailDto MapDetail(BookingDetailRow row)
        => new(
            row.BookingId,
            row.ListingId,
            row.ListingTitle,
            row.ListingAddress,
            row.Amount,
            row.Currency,
            row.Status,
            row.PaymentStatus,
            row.TxnRef,
            row.CreatedAt,
            row.ExpiresAt,
            row.DepositedAt);

    private static string CreateTxnRef() => Guid.NewGuid().ToString("N")[..20];
}
