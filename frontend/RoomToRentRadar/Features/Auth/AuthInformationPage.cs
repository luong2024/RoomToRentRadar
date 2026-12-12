namespace RoomToRentRadar.Features.Auth;

internal sealed class AuthInformationPage : ContentPage
{
    private const string SupportEmail = "Nosugarplease123@gmail.com";

    public AuthInformationPage(string topic)
    {
        var copy = AuthCopy.Current;
        Title = topic switch
        {
            "terms" => copy.Terms,
            "privacy" => copy.Privacy,
            "recovery" => copy.ForgotPassword,
            _ => copy.Support
        };
        BackgroundColor = Color.FromArgb("#FFF7F0");
        var body = new VerticalStackLayout { Padding = 24, Spacing = 16, MaximumWidthRequest = 640 };
        var heading = new Label { Text = Title, FontSize = 28, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#251713") };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        body.Add(heading);
        if (topic == "support")
        {
            body.Add(new Label { Text = $"{copy.Version} · {AppInfo.Current.VersionString} ({AppInfo.Current.BuildString})", TextColor = Color.FromArgb("#46342B") });
            var faq = new Label { Text = copy.Faq, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#251713") };
            SemanticProperties.SetHeadingLevel(faq, SemanticHeadingLevel.Level2);
            body.Add(faq);
        }

        body.Add(new Label
        {
            TextColor = Color.FromArgb("#46342B"),
            LineHeight = 1.3,
            Text = topic switch
            {
                "terms" => copy.Pick(
                    "Hướng dẫn sử dụng trong ứng dụng\n\nHãy đăng tin đúng thông tin và hình ảnh của phòng. Chỉ đánh giá phòng bạn từng thuê. Kiểm tra phòng, điều khoản và người nhận tiền trước khi đặt cọc. Sử dụng mục Báo vấn đề trong bản đồ khi thấy tin có dấu hiệu sai lệch.",
                    "In-app usage guide\n\nUse accurate listing details and photos. Review only rooms you have rented. Check the room, terms and payee before leaving a deposit. Use Report an issue on the map to flag inaccurate listings."),
                "privacy" => copy.Pick(
                    "Thông tin về dữ liệu trong phiên bản này\n\nỨng dụng dùng thông tin đăng ký để tạo tài khoản. Phiên đăng nhập được lưu trong vùng bảo mật của thiết bị. Câu trả lời về nhu cầu thuê chỉ hiện trong luồng đăng nhập và không được gửi lên máy chủ. Phiên bản này chưa thu thập dữ liệu NFC của căn cước.",
                    "Data use in this version\n\nRegistration details are used to create your account. The session is stored in secure device storage. Rental preferences only appear in the sign-in flow and are not sent to the server. This version does not collect identity card NFC data."),
                "recovery" => copy.Pick(
                    "Đặt lại mật khẩu qua email hoặc SMS chưa khả dụng. Hãy liên hệ hỗ trợ nếu cần trợ giúp về tài khoản.",
                    "Password recovery through email or SMS is not available yet. Contact support for help with your account."),
                _ => copy.Pick(
                    "Không đăng nhập được? Kiểm tra email, mật khẩu và kết nối mạng. Nếu ứng dụng báo hết phiên, đăng nhập lại.\n\nGoogle, Facebook, Face ID, số điện thoại và OTP chưa khả dụng trong bản này.\n\nNếu gặp vấn đề với tin thuê, mở Bản đồ phòng trọ và dùng mục Báo vấn đề sau khi đăng nhập.",
                    "Trouble signing in? Check your email, password and network connection. Sign in again if your session has expired.\n\nGoogle, Facebook, Face ID, phone and OTP are unavailable in this version.\n\nTo report a listing, open the room map and choose Report an issue after signing in.")
            }
        });
        if (topic is "support" or "recovery")
        {
            body.Add(new Label { Text = SupportEmail, TextColor = Color.FromArgb("#251713") });
            var contact = new Button
            {
                Text = topic == "recovery" ? copy.RecoverySupport : copy.Contact,
                BackgroundColor = Color.FromArgb("#FFF7F0"),
                TextColor = Color.FromArgb("#993300"), BorderColor = Color.FromArgb("#993300"), BorderWidth = 1,
                MinimumHeightRequest = 48, CornerRadius = 14, AutomationId = "ContactSupportButton"
            };
            var status = new Label { TextColor = Color.FromArgb("#46342B") };
            contact.Clicked += async (_, _) =>
            {
                status.Text = null;
                try
                {
                    if (Email.Default.IsComposeSupported)
                    {
                        await Email.Default.ComposeAsync(new EmailMessage
                        {
                            To = [SupportEmail],
                            Subject = topic == "recovery" ? $"RoomToRentRadar · {copy.ForgotPassword}" : "RoomToRentRadar"
                        });
                        return;
                    }
                }
                catch (Exception ex) when (ex is FeatureNotSupportedException or InvalidOperationException)
                {
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }

                await Clipboard.Default.SetTextAsync(SupportEmail);
                status.Text = copy.Pick("Đã sao chép địa chỉ hỗ trợ.", "Couldn't open email. The support address was copied.");
            };
            body.Add(contact);
            body.Add(status);
        }

        var close = new Button { Text = copy.Close, BackgroundColor = Color.FromArgb("#993300"), TextColor = Colors.White, CornerRadius = 14 };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        body.Add(close);
        Content = new ScrollView { Content = body };
    }
}
