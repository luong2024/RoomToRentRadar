namespace RoomToRentRadar.Features.Reports
{
    /// <summary>
    /// US13 / T13.2: the report form rules, kept free of MAUI types.
    /// AC2: the reason is one of <see cref="Reasons"/> (scam, wrong price, already rented) plus an optional note.
    /// The API (T13.1) accepts any reason text, so the app only ever sends one of these three.
    /// </summary>
    public static class ReportForm
    {
        public const string Scam = "Lừa đảo";
        public const string WrongPrice = "Sai giá";
        public const string AlreadyRented = "Đã cho thuê";

        public const int MaxNoteLength = 1000; // same limit as the server

        public static readonly IReadOnlyList<string> Reasons = [Scam, WrongPrice, AlreadyRented];

        /// <summary>The first problem found, or <c>null</c> when the form can be sent.</summary>
        public static string? Validate(int roomId, string? reason, string? note)
        {
            if (roomId <= 0)
            {
                return "Không xác định được tin đăng cần báo cáo.";
            }

            if (string.IsNullOrWhiteSpace(reason) || !Reasons.Contains(reason))
            {
                return "Hãy chọn lý do báo cáo.";
            }

            if ((note?.Trim().Length ?? 0) > MaxNoteLength)
            {
                return $"Ghi chú tối đa {MaxNoteLength} ký tự.";
            }

            return null;
        }
    }
}
