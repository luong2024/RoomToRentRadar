namespace RoomToRentRadar.Features.Map.Guide;

public sealed record RentalGuideStep(string Title, string Text);

public sealed record RentalGuideArticle(
    string Title, string Summary, DateOnly PublishedOn, IReadOnlyList<RentalGuideStep> Steps)
{
    public string PublishedDate => PublishedOn.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
}

internal static class RentalGuideContent
{
    private static readonly DateOnly PublishedOn = new(2026, 12, 10);

    public static IReadOnlyList<RentalGuideArticle> Articles { get; } =
    [
        new("4 việc nên thống nhất trước khi ở ghép",
            "Tiền điện chia thế nào, ai giữ tiền cọc, bạn bè có thể ở lại không? Hãy thống nhất những việc này trước khi dọn vào để cả hai biết mình đang đồng ý điều gì.",
            PublishedOn,
            [
                new("1. Chia tiền phòng và chi phí chung",
                    "Liệt kê tiền thuê, điện, nước, mạng, gửi xe và các khoản mua chung. Ghi lại khoản nào chia đều, khoản nào tính theo người dùng, ngày chuyển tiền và ai phụ trách thanh toán. Lưu hóa đơn hoặc ảnh chụp chỉ số công tơ để cả hai đối chiếu."),
                new("2. Ghi lại phần tiền cọc của từng người",
                    "Thống nhất ai chuyển tiền, mỗi người góp bao nhiêu và giữ biên nhận ở đâu. Nếu một người dọn đi trước, viết rõ thời điểm đối soát tiền cọc, cách trừ chi phí còn thiếu và việc tìm người thay thế nếu cả hai đồng ý."),
                new("3. Chốt giờ giấc và cách dùng không gian chung",
                    "Thống nhất giờ yên tĩnh, lịch vệ sinh, chỗ để đồ và cách báo trước khi có khách qua đêm. Nói rõ những việc có thể quyết định riêng và những việc cần hỏi nhau, như nuôi thú cưng hoặc cho người khác giữ chìa khóa."),
                new("4. Thỏa thuận cách xử lý khi muốn chuyển đi",
                    "Chọn một kênh trao đổi và ghi lại các thỏa thuận quan trọng. Trước khi ký hoặc chuyển tiền, hỏi người cho thuê về thời hạn báo trước và việc đổi người ở. Nếu có thay đổi, cập nhật thỏa thuận chung để tránh mỗi người nhớ một cách.")
            ]),
        new("5 bước kiểm tra phòng trọ trước khi đặt cọc",
            "Một phòng trông ổn khi đi xem vẫn có thể phát sinh chi phí hoặc bất tiện khi ở. Dùng danh sách này để kiểm tra phòng và xác nhận các điều khoản trước khi chuyển tiền.",
            PublishedOn,
            [
                new("1. Xem đúng phòng sẽ thuê",
                    "Đối chiếu số phòng, địa chỉ, diện tích sử dụng và đồ đạc đi kèm với tin đăng. Kiểm tra cửa, khóa, vết ẩm, thông gió, sóng điện thoại và ánh sáng. Khi được đồng ý, chụp lại hiện trạng để đối chiếu lúc nhận phòng."),
                new("2. Thử thiết bị và hỏi cách tính điện nước",
                    "Mở vòi nước, thử đèn, ổ cắm và các thiết bị được bàn giao. Hỏi phòng dùng công tơ riêng hay chia chung, cách ghi chỉ số và đơn giá từng khoản. Xin xem một hóa đơn hoặc ví dụ cách tính để ước lượng chi phí tháng."),
                new("3. Kiểm tra lối ra và khu vực xung quanh",
                    "Hỏi về giờ đóng cổng, khách đến, chỗ gửi xe và đường ra khi có sự cố. Thử đi từ phòng đến chỗ học hoặc chỗ làm vào giờ bạn thường di chuyển để xem đường đi, tiếng ồn và mức độ thuận tiện."),
                new("4. Đọc bản hợp đồng và xác nhận người nhận cọc",
                    "Xin bản dự thảo và kiểm tra địa chỉ, giá thuê, các khoản phí, thời hạn, điều kiện báo trước và hoàn cọc. Hỏi ai quản lý phòng và ai được nhận tiền. Đề nghị ghi các thỏa thuận quan trọng vào hợp đồng hoặc giấy xác nhận."),
                new("5. Giữ bằng chứng cho khoản tiền đã trả",
                    "Khi đã đồng ý các điều khoản, ghi rõ số tiền, phòng, mục đích thanh toán, người nhận và ngày nhận bàn giao. Giữ biên nhận hoặc chứng từ chuyển khoản cùng hợp đồng và ảnh hiện trạng. Nếu thông tin còn mâu thuẫn hoặc bạn bị thúc giục, hãy dừng để kiểm tra thêm.")
            ])
    ];
}
