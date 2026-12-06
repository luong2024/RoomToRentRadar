using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace RoomToRentRadar.Pages;

public partial class RoomListPage : ContentPage
{
    public RoomListPage()
    {
        InitializeComponent();
        LoadSampleRooms();
    }

    private void LoadSampleRooms()
    {
        var items = new[]
        {
            ("0.3 km tới ICTU", "2 ph xe máy", "Phòng khép kín ban công thoáng sát cổng chính ICTU", "Ngõ 12 Đường Z115, Xã Quyết Thắng, TP. Thái Nguyên", "1,500,000 đ", "22 m²", "Phòng khép kín"),
            ("0.6 km tới ICTU", "2 ph xe máy", "Phòng trọ sinh viên giá rẻ khu Quyết Thắng an ninh tốt", "Xóm Gò Móc, Xã Quyết Thắng, TP. Thái Nguyên", "1,300,000 đ", "20 m²", "Phòng trọ")
        };

        RoomsContainer.Children.Clear();
        foreach (var item in items)
        {
            var card = new Border
            {
                BackgroundColor = Colors.White,
                Stroke = Color.FromArgb("#E5E7EB"),
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 },
                Padding = 14
            };

            var stack = new VerticalStackLayout { Spacing = 10 };

            var photoBox = new Border
            {
                HeightRequest = 165,
                BackgroundColor = Color.FromArgb("#F3F4F6"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                Padding = 10
            };

            var badgeGrid = new Grid();
            var verifiedBadge = new Border
            {
                BackgroundColor = Color.FromArgb("#2563EB"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                Padding = new Thickness(10, 5),
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start
            };
            verifiedBadge.Content = new Label
            {
                Text = "✓ ICTU ĐÃ DUYỆT",
                TextColor = Colors.White,
                FontSize = 11,
                FontAttributes = FontAttributes.Bold
            };
            badgeGrid.Children.Add(verifiedBadge);
            photoBox.Content = badgeGrid;
            stack.Children.Add(photoBox);

            var metaRow = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            var distChip = new Border
            {
                BackgroundColor = Color.FromArgb("#1F2937"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                Padding = new Thickness(10, 5),
                HorizontalOptions = LayoutOptions.Start
            };
            distChip.Content = new Label { Text = $"📍 {item.Item1}", TextColor = Colors.White, FontSize = 11, FontAttributes = FontAttributes.Bold };

            var parkingChip = new Border
            {
                BackgroundColor = Color.FromArgb("#1F2937"),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
                Padding = new Thickness(10, 5)
            };
            parkingChip.Content = new Label { Text = $"🛵 {item.Item2}", TextColor = Colors.White, FontSize = 11, FontAttributes = FontAttributes.Bold };

            metaRow.Add(distChip, 0, 0);
            metaRow.Add(parkingChip, 1, 0);
            stack.Children.Add(metaRow);

            stack.Children.Add(new Label
            {
                Text = item.Item3,
                FontSize = 17,
                FontAttributes = FontAttributes.Bold,
                TextColor = Color.FromArgb("#111827")
            });

            stack.Children.Add(new Label
            {
                Text = $"📍 {item.Item4}",
                FontSize = 12,
                TextColor = Color.FromArgb("#6B7280")
            });

            var bottomRow = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
            var priceFormatted = new FormattedString();
            priceFormatted.Spans.Add(new Span { Text = item.Item5, FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#2563EB") });
            priceFormatted.Spans.Add(new Span { Text = " /tháng", FontSize = 12, TextColor = Color.FromArgb("#6B7280") });

            var areaBox = new Border { BackgroundColor = Color.FromArgb("#F3F4F6"), StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(8, 4) };
            areaBox.Content = new Label { Text = item.Item6, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#111827") };

            var typeBox = new Border { BackgroundColor = Color.FromArgb("#F3F4F6"), StrokeThickness = 0, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 }, Padding = new Thickness(8, 4) };
            typeBox.Content = new Label { Text = item.Item7, FontSize = 12, TextColor = Color.FromArgb("#374151") };

            bottomRow.Add(new Label { FormattedText = priceFormatted, VerticalOptions = LayoutOptions.Center }, 0, 0);
            bottomRow.Add(areaBox, 1, 0);
            bottomRow.Add(typeBox, 2, 0);
            stack.Children.Add(bottomRow);

            card.Content = stack;
            RoomsContainer.Children.Add(card);
        }
    }
}
