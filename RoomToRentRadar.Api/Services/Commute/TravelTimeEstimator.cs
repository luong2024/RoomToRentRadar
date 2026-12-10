namespace RoomToRentRadar.Api.Services.Commute;

/// <summary>
/// Ước tính thời gian theo quãng đường với tốc độ trung bình ở Thái Nguyên.
/// Cùng hằng số với MAUI <c>HaversineDistanceHelper</c> để số liệu hai bên khớp nhau.
/// </summary>
public static class TravelTimeEstimator
{
    public const double MotorbikeKmh = 28.0;
    public const double BusKmh = 18.0;
    public const int BusWaitMinutes = 3;
    public const double WalkKmh = 4.8;

    public static int MotorbikeMinutes(double distanceKm) => Math.Max(1, ToMinutes(distanceKm, MotorbikeKmh));

    public static int BusMinutes(double distanceKm) =>
        distanceKm <= 0 ? 2 : Math.Max(2, ToMinutes(distanceKm, BusKmh) + BusWaitMinutes);

    public static int WalkMinutes(double distanceKm) => Math.Max(1, ToMinutes(distanceKm, WalkKmh));

    private static int ToMinutes(double distanceKm, double speedKmh) =>
        distanceKm <= 0 ? 0 : (int)Math.Round(distanceKm / speedKmh * 60.0);
}
