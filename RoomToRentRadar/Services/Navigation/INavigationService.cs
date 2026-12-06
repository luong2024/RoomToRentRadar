using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services.Navigation;

public interface INavigationService
{
    Task GoToRoomDetailAsync(Guid listingId);

    Task GoToCheckoutAsync(Guid listingId) => Task.CompletedTask;

    /// <summary>
    /// Opens the signed SePay payment form in an in-app WebView so the payer
    /// sees the QR/checkout without leaving the app; the page pops itself when
    /// SePay redirects back through the app deep link or polling detects a terminal status.
    /// </summary>
    Task GoToSePayPaymentAsync(Guid bookingId) => Task.CompletedTask;

    /// <summary>
    /// Opens the booking detail page. <paramref name="paymentResult"/> carries the
    /// SePay return hint (for example "processing", "cancelled", or "invalid") without ever
    /// treating it as proof of payment.
    /// </summary>
    Task GoToBookingDetailAsync(Guid bookingId, string? paymentResult = null) => Task.CompletedTask;

    /// <summary>
    /// Opens the booking detail page and removes payment-flow pages
    /// (<c>SePayPaymentPage</c>, <c>CheckoutPage</c>, or a previous <c>BookingDetailPage</c>)
    /// from the active navigation stack so navigating back does not revisit stale payment screens.
    /// </summary>
    Task GoToBookingDetailReplacingPaymentFlowAsync(Guid bookingId, string? paymentResult = null)
        => GoToBookingDetailAsync(bookingId, paymentResult);

    Task GoToLoginAsync();

    Task GoToRegisterAsync();

    Task GoToRegisterAsync(AppUserRole? initialRole) => GoToRegisterAsync();

    Task GoToOtpVerificationAsync(Guid challengeId, string email) => Task.CompletedTask;

    /// <summary>Navigates to the home tab for the signed-in role.</summary>
    Task GoToRoleRootAsync(AppUserRole? role);

    Task GoToProfileAsync() => Task.CompletedTask;

    Task GoToEditProfileAsync() => Task.CompletedTask;

    Task GoToAccountSettingsAsync() => Task.CompletedTask;

    Task GoToFavouritesAsync() => Task.CompletedTask;

    Task GoToMyListingsAsync() => Task.CompletedTask;

    Task GoToMyBookingsAsync() => Task.CompletedTask;

    Task GoToListingEditorAsync(Guid? listingId = null);

    Task GoToListingPhotoManagerAsync(Guid listingId) => Task.CompletedTask;

    Task GoToDirectionsAsync(
        double destinationLat,
        double destinationLng,
        double? originLat,
        double? originLng);

    Task GoToComparisonAsync();

    Task GoToModerationReportReviewAsync(ModerationReportGroupItem group) => Task.CompletedTask;

    Task GoToListingChatAsync(Guid listingId) => Task.CompletedTask;

    Task GoToChatConversationAsync(Guid conversationId) => Task.CompletedTask;

    Task GoToChatInboxAsync() => Task.CompletedTask;

    Task GoBackAsync();
}
