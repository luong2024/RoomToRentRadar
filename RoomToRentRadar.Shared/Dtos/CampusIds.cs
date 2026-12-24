namespace RoomToRentRadar.Shared.Dtos;

/// <summary>Mã cơ sở (campus) dùng chung API + MAUI, tránh lặp chuỗi "ictu-main".</summary>
public static class CampusIds
{
    public const string IctuMain = "ictu-main";
    public const string IctuDorm = "ictu-dorm";
    public const string TnuCenter = "tnu-center";
    public const string TuafMain = "tuaf-main";

    // US18 / T18.1 — 9 trường đại học tại TP. Thái Nguyên (khớp CampusPicker MAUI T18.3).
    public const string TnusMain = "tnus-main";
    public const string TuebaMain = "tueba-main";
    public const string TnutMain = "tnut-main";
    public const string TnueMain = "tnue-main";
    public const string TumpMain = "tump-main";
    public const string SflMain = "sfl-main";
    public const string IsTnuMain = "is-tnu-main";

    /// <summary>Campus mặc định khi request không gửi campusId.</summary>
    public const string Default = IctuMain;

    /// <summary>9 trường đại học, theo thứ tự hiển thị trên CampusPicker.</summary>
    public static IReadOnlyList<string> Universities { get; } =
    [
        IctuMain, TnusMain, TuebaMain, TuafMain, TnutMain, TnueMain, TumpMain, SflMain, IsTnuMain
    ];

    public static string OrDefault(string? campusId) =>
        string.IsNullOrWhiteSpace(campusId) ? Default : campusId.Trim();
}
