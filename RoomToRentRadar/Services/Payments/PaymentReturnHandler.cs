using RoomToRentRadar.Services.Navigation;

namespace RoomToRentRadar.Services.Payments;

public sealed class PaymentReturnHandler(INavigationService navigationService)
{
    public const string ReturnScheme = "roomtoradar";
    public const string ReturnHost = "payment";
    public const string ReturnPath = "return";

    private const string BookingIdParameter = "booking_id";
    private const string PaymentResultParameter = "result";

    /// <summary>
    /// Runs the app link flow for the SePay return deep link. The URL hint
    /// ("processing"/"cancelled"/"invalid") only drives a banner; the booking detail page
    /// still reads the authoritative server state.
    /// </summary>
    public async Task HandleAsync(Uri uri)
    {
        if (!IsPaymentReturnLink(uri))
        {
            return;
        }

        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue(BookingIdParameter, out var rawBookingId)
            || !Guid.TryParse(rawBookingId, out var bookingId))
        {
            return;
        }

        query.TryGetValue(PaymentResultParameter, out var paymentResult);

        try
        {
            await navigationService.GoToBookingDetailReplacingPaymentFlowAsync(bookingId, paymentResult);
        }
        catch (Exception)
        {
            // Shell may not be ready during a cold start; the booking remains
            // reachable once the app finishes launching.
        }
    }

    public static bool IsPaymentReturnLink(Uri uri)
        => string.Equals(uri.Scheme, ReturnScheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, ReturnHost, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.Trim('/').Equals(ReturnPath, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> ParseQuery(string? query)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
        {
            return values;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator < 0 ? pair : pair[..separator];
            var value = separator < 0 ? string.Empty : pair[(separator + 1)..];
            values[Uri.UnescapeDataString(key)] = Uri.UnescapeDataString(value);
        }

        return values;
    }
}
