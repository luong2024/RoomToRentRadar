using System.Runtime.CompilerServices;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

[assembly: InternalsVisibleTo("RoomToRentRadarUnitTests")]

namespace RoomToRentRadar.Application.Payments;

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
