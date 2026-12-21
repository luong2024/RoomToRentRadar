using System.Globalization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Payments;

internal static class PaymentEvidenceRules
{
    private const string ExpectedCurrency = "VND";

    public static bool IsActiveOrder(PaymentOrderStatus status) =>
        status is PaymentOrderStatus.Created or PaymentOrderStatus.Pending;

    public static bool IsOpenAttempt(PaymentAttemptStatus status) =>
        status is PaymentAttemptStatus.Initiated or PaymentAttemptStatus.Launched;

    public static bool IsVnd(string? currency) =>
        string.Equals(currency?.Trim(), ExpectedCurrency, StringComparison.OrdinalIgnoreCase);

    public static bool TryParseVndAmount(string? rawAmount, out long amount)
    {
        amount = 0;
        var trimmed = rawAmount?.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
            long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out amount);
    }
}
