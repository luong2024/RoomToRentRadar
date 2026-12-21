using RoomToRentRadar.Services.Profile;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ProfileInputHelpersTests
{
    [TestCase(5242880, false)]
    [TestCase(5242881, true)]
    public async Task ReadKycImageAsync_EnforcesFiveMiBBoundary(int size, bool tooLarge)
    {
        using var stream = new MemoryStream(new byte[size]);
        var result = await ProfileInputHelpers.ReadKycImageAsync(stream);
        Assert.That(result?.Length, Is.EqualTo(tooLarge ? null : size));
    }

    [TestCase(null, true)]
    [TestCase("+84 912-345-678", true)]
    [TestCase("0212345678", false)]
    public void IsValidVietnamesePhoneNumber_ValidatesNormalizedInput(string? value, bool expected)
    {
        Assert.That(ProfileInputHelpers.IsValidVietnamesePhoneNumber(value), Is.EqualTo(expected));
    }

    [TestCase(1048576, false)]
    [TestCase(1048577, true)]
    public async Task ReadAvatarAsync_EnforcesSizeLimit(int size, bool tooLarge)
    {
        using var stream = new MemoryStream(new byte[size]);

        var result = await ProfileInputHelpers.ReadAvatarAsync(stream);

        Assert.That(result.TooLarge, Is.EqualTo(tooLarge));
        Assert.That(result.Bytes?.Length, Is.EqualTo(tooLarge ? null : size));
    }
}
