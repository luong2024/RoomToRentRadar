using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Payments;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class BookingRepository(AppDbContext dbContext) : IBookingRepository
{
    public async Task<BookingCheckoutTarget?> FindCheckoutTargetAsync(
        Guid listingId,
        CancellationToken cancellationToken)
        => await dbContext.Listings
            .AsNoTracking()
            .Where(listing => listing.Id == listingId)
            .Select(listing => new BookingCheckoutTarget(
                listing.Id,
                listing.OwnerId,
                listing.Title,
                listing.Address,
                listing.Deposit,
                listing.Status))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsAsync(Guid bookingId, CancellationToken cancellationToken)
        => dbContext.Bookings
            .AsNoTracking()
            .AnyAsync(booking => booking.Id == bookingId, cancellationToken);

    public Task<bool> HasActiveBookingAsync(Guid listingId, CancellationToken cancellationToken)
        => dbContext.Bookings
            .AsNoTracking()
            .AnyAsync(
                booking => booking.ListingId == listingId
                    && (booking.Status == BookingStatus.PendingPayment
                        || booking.Status == BookingStatus.Deposited),
                cancellationToken);

    public Task<bool> HasActiveBookingForRenterAsync(
        Guid listingId,
        Guid renterId,
        CancellationToken cancellationToken)
        => dbContext.Bookings
            .AsNoTracking()
            .AnyAsync(
                booking => booking.ListingId == listingId
                    && booking.RenterId == renterId
                    && (booking.Status == BookingStatus.PendingPayment
                        || booking.Status == BookingStatus.Deposited),
                cancellationToken);

    public async Task<IReadOnlyList<BookingDetailRow>> GetDetailsForRenterAsync(
        Guid renterId,
        CancellationToken cancellationToken)
        => await ProjectDetails(dbContext.Bookings
                .AsNoTracking()
                .Where(booking => booking.RenterId == renterId)
                .OrderByDescending(booking => booking.CreatedAt)
                .ThenBy(booking => booking.Id))
            .ToListAsync(cancellationToken);

    public async Task<BookingDetailRow?> GetDetailAsync(
        Guid bookingId,
        Guid renterId,
        CancellationToken cancellationToken)
        => await ProjectDetails(dbContext.Bookings
                .AsNoTracking()
                .Where(booking => booking.Id == bookingId && booking.RenterId == renterId))
            .FirstOrDefaultAsync(cancellationToken);

    private static IQueryable<BookingDetailRow> ProjectDetails(IQueryable<Booking> bookings)
        => bookings.Select(booking => new BookingDetailRow(
            booking.Id,
            booking.ListingId,
            booking.Listing!.Title,
            booking.Listing.Address,
            booking.Amount,
            booking.Currency,
            booking.Status,
            booking.Payments
                .OrderByDescending(payment => payment.CreatedAt)
                .ThenBy(payment => payment.Id)
                .Select(payment => (PaymentStatus?)payment.Status)
                .FirstOrDefault(),
            booking.Payments
                .OrderByDescending(payment => payment.CreatedAt)
                .ThenBy(payment => payment.Id)
                .Select(payment => payment.TxnRef)
                .FirstOrDefault(),
            booking.CreatedAt,
            booking.ExpiresAt,
            booking.DepositedAt,
            booking.Payments
                .OrderByDescending(payment => payment.CreatedAt)
                .ThenBy(payment => payment.Id)
                .Select(payment => (Guid?)payment.Id)
                .FirstOrDefault()));

    public async Task<bool> TryCreateAsync(
        Booking booking,
        Payment payment,
        CancellationToken cancellationToken)
    {
        dbContext.Bookings.Add(booking);
        dbContext.Payments.Add(payment);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (IsActiveBookingUniqueViolation(ex))
        {
            // The partial unique index rejected a concurrent active booking.
            dbContext.Entry(booking).State = EntityState.Detached;
            dbContext.Entry(payment).State = EntityState.Detached;
            return false;
        }
    }

    private static bool IsActiveBookingUniqueViolation(DbUpdateException exception)
    {
        if (exception.InnerException is not SqliteException sqliteException)
        {
            return false;
        }

        const int sqliteConstraint = 19;
        const int sqliteConstraintUnique = 2067;
        return sqliteException.SqliteErrorCode == sqliteConstraint
            && (sqliteException.SqliteExtendedErrorCode == sqliteConstraintUnique
                || sqliteException.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
            && (sqliteException.Message.Contains("bookings.listing_id", StringComparison.OrdinalIgnoreCase)
                || sqliteException.Message.Contains("ux_bookings_listing_id_active", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<bool> TryCancelDemoBookingAsync(
        Guid renterId,
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken)
    {
        // Lock before reading so concurrent cancellations see the committed refund.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var booking = await dbContext.Bookings
            .AsNoTracking()
            .Where(entry => entry.Id == bookingId && entry.RenterId == renterId)
            .Select(entry => new { entry.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (booking is null)
        {
            return false;
        }

        var payment = await dbContext.Payments
            .AsNoTracking()
            .Where(entry => entry.BookingId == bookingId)
            .OrderByDescending(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .Select(entry => new { entry.Id, entry.Status, entry.TxnRef, entry.ProviderTransactionId })
            .FirstOrDefaultAsync(cancellationToken);
        if (payment is null
            || !payment.TxnRef.StartsWith("demo-", StringComparison.Ordinal)
            || !string.Equals(payment.ProviderTransactionId, payment.TxnRef, StringComparison.Ordinal))
        {
            return false;
        }

        if (booking.Status == BookingStatus.Cancelled && payment.Status == PaymentStatus.Refunded)
        {
            return true;
        }

        if (booking.Status != BookingStatus.Deposited || payment.Status != PaymentStatus.Succeeded)
        {
            return false;
        }

        var cancelled = await dbContext.Bookings
            .Where(entry => entry.Id == bookingId && entry.RenterId == renterId
                && entry.Status == BookingStatus.Deposited)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.Status, BookingStatus.Cancelled)
                .SetProperty(entry => entry.ClosedAt, closedAtUtc), cancellationToken);
        if (cancelled != 1)
        {
            return false;
        }

        var refunded = await dbContext.Payments
            .Where(entry => entry.Id == payment.Id && entry.BookingId == bookingId
                && entry.Status == PaymentStatus.Succeeded
                && entry.TxnRef == payment.TxnRef && entry.ProviderTransactionId == payment.TxnRef)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.Status, PaymentStatus.Refunded), cancellationToken);
        if (refunded != 1)
        {
            // Roll back both rows so a room is never released without its refund.
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> TryCancelActiveBookingAsync(
        Guid renterId,
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var affected = await dbContext.Bookings
            .Where(entry => entry.Id == bookingId
                && entry.RenterId == renterId
                && (entry.Status == BookingStatus.PendingPayment || entry.Status == BookingStatus.Deposited))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.Status, BookingStatus.Cancelled)
                .SetProperty(entry => entry.ClosedAt, closedAtUtc), cancellationToken);
        if (affected != 1)
        {
            return false;
        }

        await dbContext.Payments
            .Where(entry => entry.BookingId == bookingId && entry.Status == PaymentStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(entry => entry.Status, PaymentStatus.Failed)
                .SetProperty(entry => entry.CompletedAt, closedAtUtc), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> MarkDepositedAsync(
        Guid bookingId,
        DateTime depositedAtUtc,
        CancellationToken cancellationToken)
        => await dbContext.Bookings
            .Where(booking => booking.Id == bookingId
                && booking.Status == BookingStatus.PendingPayment)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(booking => booking.Status, BookingStatus.Deposited)
                    .SetProperty(booking => booking.DepositedAt, depositedAtUtc),
                cancellationToken) > 0;

    public async Task<bool> MarkCancelledAsync(
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken)
        => await CloseAsync(bookingId, BookingStatus.Cancelled, closedAtUtc, cancellationToken);

    public async Task<bool> MarkExpiredAsync(
        Guid bookingId,
        DateTime closedAtUtc,
        CancellationToken cancellationToken)
        => await CloseAsync(bookingId, BookingStatus.Expired, closedAtUtc, cancellationToken);

    private async Task<bool> CloseAsync(
        Guid bookingId,
        BookingStatus status,
        DateTime closedAtUtc,
        CancellationToken cancellationToken)
        => await dbContext.Bookings
            .Where(booking => booking.Id == bookingId
                && booking.Status == BookingStatus.PendingPayment)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(booking => booking.Status, status)
                    .SetProperty(booking => booking.ClosedAt, closedAtUtc),
                cancellationToken) > 0;

    public async Task<IReadOnlyList<DueBooking>> GetDueForExpiryAsync(
        DateTime utcNow,
        int limit,
        CancellationToken cancellationToken)
        => await dbContext.Bookings
            .AsNoTracking()
            .Where(booking => booking.Status == BookingStatus.PendingPayment
                && booking.ExpiresAt <= utcNow)
            .OrderBy(booking => booking.ExpiresAt)
            .Take(limit)
            .Select(booking => new DueBooking(
                booking.Id,
                booking.Payments
                    .Where(payment => payment.Status == PaymentStatus.Pending)
                    .Select(payment => payment.Id)
                    .FirstOrDefault(),
                booking.RenterId,
                booking.ListingId,
                booking.Listing!.Title))
            .ToListAsync(cancellationToken);
}
