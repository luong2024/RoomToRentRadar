using System.Globalization;

namespace RoomToRentRadar.Views.RoomListings;

/// <summary>
/// Android-safe VND currency formatting behavior for Entry controls.
/// Formats digits with Vietnamese dot thousand separators (e.g. "2.000.000") and clamps
/// CursorPosition to the actual platform text length to prevent Android IndexOutOfBoundsException.
/// Pair with Keyboard="Telephone" so Android's numeric keypad does not strip multiple '.' separators.
/// </summary>
public sealed class VndCurrencyEntryBehavior : Behavior<Entry>
{
    private const int MaxDigits = 11;
    private static readonly CultureInfo ViCulture = new("vi-VN");
    private bool _isUpdating;

    protected override void OnAttachedTo(Entry bindable)
    {
        base.OnAttachedTo(bindable);
        bindable.TextChanged += OnTextChanged;
    }

    protected override void OnDetachingFrom(Entry bindable)
    {
        base.OnDetachingFrom(bindable);
        bindable.TextChanged -= OnTextChanged;
    }

    public static string FormatVndInput(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return string.Empty;
        }

        var trimmed = rawInput.Trim();

        // Never strip commas, signs, letters, or leading "0." decimals into a different whole number;
        // leave invalid input visible so field validation reports the error directly at the input.
        if (trimmed.StartsWith("0.", StringComparison.Ordinal))
        {
            return trimmed;
        }

        foreach (var ch in trimmed)
        {
            if (!char.IsDigit(ch) && ch != '.' && ch != ' ')
            {
                return trimmed;
            }
        }

        var digits = new string(trimmed.Where(char.IsDigit).Take(MaxDigits).ToArray());
        if (string.IsNullOrEmpty(digits))
        {
            return string.Empty;
        }

        return decimal.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value.ToString("N0", ViCulture)
            : trimmed;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isUpdating || sender is not Entry entry)
        {
            return;
        }

        var formatted = FormatVndInput(e.NewTextValue);
        if (string.Equals(entry.Text, formatted, StringComparison.Ordinal))
        {
            return;
        }

        _isUpdating = true;
        try
        {
            entry.Text = formatted;
            var safeLength = entry.Text?.Length ?? 0;
            entry.CursorPosition = Math.Min(formatted.Length, safeLength);
        }
        finally
        {
            _isUpdating = false;
        }
    }
}
