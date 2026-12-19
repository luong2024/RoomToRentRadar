using System.Runtime.CompilerServices;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

// Application payment helpers are internal; grant the unit-test assembly access (matches the
// InternalsVisibleTo.cs convention used by Client.Adapters, Datastore.Sqlite and Infrastructure).
[assembly: InternalsVisibleTo("RoomToRentRadarUnitTests")]

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// BR-PAY-01 use-case payer eligibility: only an existing, active <see cref="UserRole.Student"/> or
/// <see cref="UserRole.Admin"/> account may create or manage room-deposit payments. Locked accounts are
/// rejected before role checks, and a missing user maps to 401.
/// </summary>
internal static class PaymentPayerEligibilityGuard
{
    public static void EnsureEligible(User? user, DateTime utcNow)
    {
        if (user is null)
        {
            throw new InvalidTokenException("Authenticated user was not found.");
        }

        if (user.IsLockedOut(utcNow))
        {
            if (user.IsLockedByAdmin)
            {
                throw new AccountLockedException(user.AdminLockReason);
            }

            throw new AccountLockedException(user.LockoutEndUtc ?? utcNow);
        }

        if (user.Role is not (UserRole.Student or UserRole.Admin))
        {
            throw new PaymentNotAllowedException();
        }
    }
}
