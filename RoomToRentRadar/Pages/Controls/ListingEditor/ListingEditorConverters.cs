using System.Globalization;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadar.Pages.Controls.ListingEditor;

/// <summary>BR-I18N-01: shows a resource key (photo upload state) as its localized text.</summary>
public sealed class ResourceKeyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key && !string.IsNullOrWhiteSpace(key) ? AppResources.GetString(key) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when the value is the enum member named by the parameter (tile and chip states).</summary>
public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && string.Equals(value.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Boolean negation for one-way XAML bindings.</summary>
public sealed class InvertedBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;
}

/// <summary>True when the text is not empty (an inline error label only shows while it has a message).</summary>
public sealed class HasTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text && !string.IsNullOrWhiteSpace(text);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True while the wizard is on or past the numbered progress bar (1–4).</summary>
public sealed class StepReachedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ListingEditorStep step &&
        int.TryParse(parameter?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bar) &&
        Order(step) >= bar;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static int Order(ListingEditorStep step) => step switch
    {
        ListingEditorStep.Photos => 1,
        ListingEditorStep.Details => 2,
        ListingEditorStep.Location => 3,
        ListingEditorStep.Amenities => 4,
        _ => 5 // Review and Submitted fill the whole bar.
    };
}
