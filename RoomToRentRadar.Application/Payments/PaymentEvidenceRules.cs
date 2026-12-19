using System.Globalization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// Shared evidence rules for webhook and reconciliation flows: VND currency/amount parsing
/// (BR-PAY-07/09) and active-order/open-attempt state predicates (BR-PAY-13).
/// </summary>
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
