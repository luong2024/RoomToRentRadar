using System.Globalization;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Models.Deposits;

/// <summary>
/// Read-only checkout presentation model derived from Backend room detail data and authenticated student session.
/// Clearly separates monthly rent from deposit amount and enforces client-side display eligibility hints
/// while deferring final authorization and pricing authority to the Backend.
/// </summary>
public sealed record DepositCheckoutSummary(
    string RoomId,
    string RoomTitle,
    string? RoomImageUrl,
    string RoomAddress,
    string? UnitLabel,
    string? LandlordName,
    string StudentEmail,
    decimal MonthlyRentVnd,
    decimal? DepositAmountVnd,
    string Currency,
    string ProviderDisplayName,
    bool IsRoomAvailable,
    int? AvailableRoomCount,
    string? UnavailableMessage)
{
    public const string DefaultCurrency = "VND";
    public const string DefaultSandboxProviderDisplay = "MoMo (Sandbox)";
    public const decimal MinSandboxDepositVnd = 1_000m;
    public const decimal MaxSandboxDepositVnd = 50_000_000m;

    public bool HasRoomImage => !string.IsNullOrWhiteSpace(RoomImageUrl);

    public bool HasUnitLabel => !string.IsNullOrWhiteSpace(UnitLabel);

    public bool HasLandlordName => !string.IsNullOrWhiteSpace(LandlordName);

    public bool HasAvailableCapacity => AvailableRoomCount is null || AvailableRoomCount.Value > 0;

    public bool HasPositiveDeposit => DepositAmountVnd is > 0m;

    public bool IsWholeVndDeposit =>
        DepositAmountVnd is decimal amount && decimal.Truncate(amount) == amount;

    public bool IsDepositWithinSandboxBounds =>
        DepositAmountVnd is decimal amount &&
        amount >= MinSandboxDepositVnd &&
        amount <= MaxSandboxDepositVnd;

    public bool HasValidDepositAmount =>
        HasPositiveDeposit && IsWholeVndDeposit && IsDepositWithinSandboxBounds;

    public bool IsEligibleForCheckout =>
        !string.IsNullOrWhiteSpace(RoomId) &&
        IsRoomAvailable &&
        HasAvailableCapacity &&
        HasValidDepositAmount;

    public static DepositCheckoutSummary FromRoomDetail(RoomDetailModel room, AuthUser? student)
    {
        ArgumentNullException.ThrowIfNull(room);

        var imageUrl = room.ImageUrls.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
        var rawLandlord = room.ContactInformation?.ContactName;
        if (string.IsNullOrWhiteSpace(rawLandlord) &&
            !string.IsNullOrWhiteSpace(room.LandlordName) &&
            !string.Equals(room.LandlordName, "Landlord information unavailable", StringComparison.OrdinalIgnoreCase))
        {
            rawLandlord = room.LandlordName;
        }

        return new DepositCheckoutSummary(
            RoomId: room.Id?.Trim() ?? string.Empty,
            RoomTitle: room.Title?.Trim() ?? string.Empty,
            RoomImageUrl: string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl.Trim(),
            RoomAddress: room.Address?.Trim() ?? string.Empty,
            UnitLabel: string.IsNullOrWhiteSpace(room.UnitLabel) ? null : room.UnitLabel.Trim(),
            LandlordName: string.IsNullOrWhiteSpace(rawLandlord) ? null : rawLandlord.Trim(),
            StudentEmail: student?.Email?.Trim() ?? string.Empty,
            MonthlyRentVnd: room.Price,
            DepositAmountVnd: room.Deposit,
            Currency: DefaultCurrency,
            ProviderDisplayName: DefaultSandboxProviderDisplay,
            IsRoomAvailable: room.IsAvailable && room.Status == ListingStatus.Available,
            AvailableRoomCount: room.AvailableRoomCount,
            UnavailableMessage: string.IsNullOrWhiteSpace(room.UnavailableMessage) ? null : room.UnavailableMessage.Trim());
    }

    public DepositCheckoutSummary WithAuthoritativeTransaction(DepositTransactionDto transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var providerDisplay = string.IsNullOrWhiteSpace(transaction.Provider)
            ? ProviderDisplayName
            : $"{transaction.Provider} ({transaction.Environment})";

        return this with
        {
            RoomTitle = string.IsNullOrWhiteSpace(transaction.RoomTitle) ? RoomTitle : transaction.RoomTitle,
            DepositAmountVnd = transaction.AmountVnd,
            Currency = string.IsNullOrWhiteSpace(transaction.Currency) ? Currency : transaction.Currency,
            ProviderDisplayName = providerDisplay
        };
    }
}

/// <summary>
/// Locale-aware VND currency formatting helper for deposit checkout and payment result views.
/// </summary>
public static class DepositCurrencyFormatter
{
    public static string FormatAmount(decimal amount, string? currency, CultureInfo? culture = null)
    {
        var activeCulture = culture ?? CultureInfo.CurrentUICulture;
        var numberFormat = activeCulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo("vi-VN")
            : CultureInfo.GetCultureInfo("en-US");

        var normalizedCurrency = string.IsNullOrWhiteSpace(currency)
            ? DepositCheckoutSummary.DefaultCurrency
            : currency.Trim().ToUpperInvariant();

        var formattedNumber = amount.ToString("N0", numberFormat);
        return string.Equals(normalizedCurrency, DepositCheckoutSummary.DefaultCurrency, StringComparison.Ordinal)
            ? $"{formattedNumber} ₫"
            : $"{formattedNumber} {normalizedCurrency}";
    }
}
