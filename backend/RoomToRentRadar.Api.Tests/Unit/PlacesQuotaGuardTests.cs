using Microsoft.Extensions.Options;
using RoomToRentRadar.Infrastructure.Places;
using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class PlacesQuotaGuardTests
{
    private static readonly DateTime NoonUtc = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void TryAcquire_WithinMinuteLimit_AllowsCallsThenRejects()
    {
        var guard = CreateGuard(perMinute: 3, dailyBudget: 100);

        Assert.Multiple(() =>
        {
            Assert.That(guard.TryAcquire(NoonUtc), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(1)), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(2)), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(3)), Is.False);
        });
    }

    [Test]
    public void TryAcquire_WindowSlidesAfterMinute_AllowsAgain()
    {
        var guard = CreateGuard(perMinute: 1, dailyBudget: 100);

        Assert.Multiple(() =>
        {
            Assert.That(guard.TryAcquire(NoonUtc), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(30)), Is.False);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(61)), Is.True);
        });
    }

    [Test]
    public void TryAcquire_DailyBudgetExhausted_RejectsUntilNextUtcDay()
    {
        var guard = CreateGuard(perMinute: 100, dailyBudget: 2);

        Assert.Multiple(() =>
        {
            Assert.That(guard.TryAcquire(NoonUtc), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(1)), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddSeconds(2)), Is.False);

            var nextDay = NoonUtc.AddDays(1);
            Assert.That(guard.TryAcquire(nextDay), Is.True);
        });
    }

    [TestCase(0)]
    [TestCase(-5)]
    public void TryAcquire_NonPositiveLimits_FallBackToOneCall(int limit)
    {
        var guard = CreateGuard(perMinute: limit, dailyBudget: limit);

        Assert.Multiple(() =>
        {
            Assert.That(guard.TryAcquire(NoonUtc), Is.True);
            Assert.That(guard.TryAcquire(NoonUtc.AddMinutes(2)), Is.False);
        });
    }

    private static PlacesQuotaGuard CreateGuard(int perMinute, int dailyBudget)
        => new(Options.Create(new NearbyOptions
        {
            RateLimitPerMinute = perMinute,
            DailyCallBudget = dailyBudget
        }));
}
