using System.Globalization;

namespace RoomToRentRadar.Features.Auth;

internal sealed class RentalQuestionsPage : ContentPage
{
    private readonly TaskCompletionSource<string?> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _answer;

    public RentalQuestionsPage()
    {
        var copy = AuthCopy.Current;
        BackgroundColor = Color.FromArgb("#FFF7F0");
        var form = new VerticalStackLayout { Padding = 24, Spacing = 14, MaximumWidthRequest = 500 };
        form.Add(new Label { Text = copy.NeedsTitle, FontSize = 28, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#251713") });
        form.Add(new Label { Text = copy.NeedsIntro, TextColor = Color.FromArgb("#46342B") });
        var area = AddField(copy.AreaHint, string.Empty, Keyboard.Text, 80, "RentalAreaEntry");
        var budget = AddField(copy.BudgetHint, string.Empty, Keyboard.Numeric, 10, "RentalBudgetEntry");
        var amenities = AddField(copy.Amenities, copy.AmenitiesHint, Keyboard.Text, 120, "RentalAmenitiesEntry");
        var size = AddField(copy.AreaSize, copy.SizeHint, Keyboard.Numeric, 9, "RentalSizeEntry");
        var error = new Label { IsVisible = false, TextColor = Color.FromArgb("#A32922"), AutomationId = "RentalQuestionsError" };
        form.Add(error);
        var next = new Button { Text = copy.Next, BackgroundColor = Color.FromArgb("#993300"), TextColor = Colors.White, CornerRadius = 14, AutomationId = "RentalQuestionsContinue" };
        var skip = new Button { Text = copy.Skip, TextColor = Color.FromArgb("#993300"), BackgroundColor = Colors.Transparent, AutomationId = "RentalQuestionsSkip" };
        next.Clicked += async (_, _) =>
        {
            var amount = budget.Text?.Trim();
            string? rent = null;
            if (!string.IsNullOrEmpty(amount))
            {
                if (!long.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
                {
                    error.Text = copy.InvalidBudget;
                    error.IsVisible = true;
                    return;
                }
                rent = value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
            }

            var sizeText = size.Text?.Trim();
            string? floorArea = null;
            if (!string.IsNullOrEmpty(sizeText))
            {
                if (!decimal.TryParse(sizeText.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var squareMetres) || squareMetres <= 0)
                {
                    error.Text = copy.InvalidSize;
                    error.IsVisible = true;
                    return;
                }

                floorArea = $"{squareMetres:G} m²";
            }

            next.IsEnabled = skip.IsEnabled = false;
            _answer = string.Join(" · ", new[] { area.Text?.Trim(), rent, amenities.Text?.Trim(), floorArea }
                .Where(part => !string.IsNullOrEmpty(part)));
            await Navigation.PopModalAsync();
            _response.TrySetResult(_answer);
        };
        skip.Clicked += async (_, _) =>
        {
            next.IsEnabled = skip.IsEnabled = false;
            _answer = string.Empty;
            await Navigation.PopModalAsync();
            _response.TrySetResult(_answer);
        };
        form.Add(next);
        form.Add(skip);
        Content = new ScrollView { Content = form };

        Entry AddField(string label, string placeholder, Keyboard keyboard, int maxLength, string id)
        {
            form.Add(new Label { Text = label, TextColor = Color.FromArgb("#251713"), FontAttributes = FontAttributes.Bold });
            var entry = new Entry
            {
                Placeholder = placeholder,
                Keyboard = keyboard,
                MaxLength = maxLength,
                TextColor = Colors.Black,
                BackgroundColor = Colors.White,
                MinimumHeightRequest = 46,
                AutomationId = id
            };
            SemanticProperties.SetDescription(entry, label);
            form.Add(entry);
            return entry;
        }
    }

    internal static async Task<string?> AskAsync(INavigation navigation)
    {
        var page = new RentalQuestionsPage();
        await navigation.PushModalAsync(page);
        return await page._response.Task;
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_answer is null) _response.TrySetResult(null);
    }
}
