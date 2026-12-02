using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar.Api.BackgroundJobs;
using RoomToRentRadar.Ports.Inbound.UseCases.Photos;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// BR-MED-03 / ADR-008 / system-architecture §6.4: the disk ↔ DB reconciliation job honors
/// <c>Media:Reconciliation:Enabled</c> and <c>Media:Reconciliation:IntervalMinutes</c>, resolves its use
/// case only inside a lazy scope, and never sweeps at startup.
/// </summary>
[TestFixture]
public class MediaReconciliationServiceTests
{
    [Test]
    public void ResolveInterval_NotConfigured_DefaultsToSixtyMinutes()
    {
        Assert.That(
            MediaReconciliationService.ResolveInterval(BuildConfiguration()),
            Is.EqualTo(TimeSpan.FromMinutes(60)));
    }

    [Test]
    public void ResolveInterval_Configured_ReturnsConfiguredInterval()
    {
        var configuration = BuildConfiguration(("Media:Reconciliation:IntervalMinutes", "15"));

        Assert.That(
            MediaReconciliationService.ResolveInterval(configuration),
            Is.EqualTo(TimeSpan.FromMinutes(15)));
    }

    [TestCase("abc")]
    [TestCase("")]
    [TestCase("0")]
    [TestCase("-5")]
    [TestCase("NaN")]
    public void ResolveInterval_InvalidOrNonPositive_FallsBackToSixtyMinutes(string value)
    {
        var configuration = BuildConfiguration(("Media:Reconciliation:IntervalMinutes", value));

        Assert.That(
            MediaReconciliationService.ResolveInterval(configuration),
            Is.EqualTo(TimeSpan.FromMinutes(60)));
    }

    [Test]
    public void ResolveInterval_OverflowsTimeSpan_FallsBackToSixtyMinutes()
    {
        // A huge but finite double would make TimeSpan.FromMinutes throw OverflowException and fault
        // the BackgroundService; it must fall back to the default instead.
        var configuration = BuildConfiguration(("Media:Reconciliation:IntervalMinutes", "1e300"));

        Assert.That(
            MediaReconciliationService.ResolveInterval(configuration),
            Is.EqualTo(TimeSpan.FromMinutes(60)));
    }

    [Test]
    public void ResolveInterval_AboveTimerMaximum_FallsBackToSixtyMinutes()
    {
        // PeriodicTimer rejects periods beyond uint.MaxValue - 1 ms (~49.7 days); a configured
        // interval above that must fall back instead of faulting the BackgroundService at startup.
        var configuration = BuildConfiguration(("Media:Reconciliation:IntervalMinutes", "100000"));

        Assert.That(
            MediaReconciliationService.ResolveInterval(configuration),
            Is.EqualTo(TimeSpan.FromMinutes(60)));
    }

    [Test]
    public async Task StartAsync_WhenDisabled_ReturnsWithoutCreatingAScope()
    {
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var configuration = BuildConfiguration(("Media:Reconciliation:Enabled", "false"));
        var service = new MediaReconciliationService(
            scopeFactory,
            configuration,
            NullLogger<MediaReconciliationService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        scopeFactory.DidNotReceive().CreateScope();
    }

    [Test]
    public async Task StartAsync_WhenEnabled_DoesNotReconcileAtStartup()
    {
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        var configuration = BuildConfiguration(("Media:Reconciliation:Enabled", "true"));
        var service = new MediaReconciliationService(
            scopeFactory,
            configuration,
            NullLogger<MediaReconciliationService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        await service.StopAsync(CancellationToken.None);

        scopeFactory.DidNotReceive().CreateScope();
    }

    [Test]
    public async Task ExecuteAsync_FailedTick_RetriesAndSucceedsOnTheNextTick()
    {
        var useCase = Substitute.For<IReconcileMediaStorageUseCase>();
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IReconcileMediaStorageUseCase)).Returns(useCase);
        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);
        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        var calls = 0;
        var secondCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        useCase.ExecuteAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return Task.FromException<MediaReconciliationResult>(
                    new InvalidOperationException("first sweep failed"));
            }

            secondCall.TrySetResult();
            return Task.FromResult(new MediaReconciliationResult(0, 0, 0, 0, 0, 0));
        });

        // 0.001 minutes = 60 ms, so the retry tick lands quickly without any long sleep.
        var configuration = BuildConfiguration(
            ("Media:Reconciliation:Enabled", "true"),
            ("Media:Reconciliation:IntervalMinutes", "0.001"));
        var service = new MediaReconciliationService(
            scopeFactory,
            configuration,
            NullLogger<MediaReconciliationService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await secondCall.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.GreaterThanOrEqualTo(2), "A failed tick must not stop the retry loop.");
            Assert.That(scopeFactory.ReceivedCalls().Count(), Is.GreaterThanOrEqualTo(2),
                "Every tick must resolve a fresh scope.");
            Assert.That(provider.ReceivedCalls().Count(), Is.GreaterThanOrEqualTo(2),
                "Every tick must resolve the reconciliation use case.");
        });
    }

    [Test]
    public void Constructor_NullDependencies_ThrowArgumentNullException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => new MediaReconciliationService(
                null!,
                BuildConfiguration(),
                NullLogger<MediaReconciliationService>.Instance));
            Assert.Throws<ArgumentNullException>(() => new MediaReconciliationService(
                Substitute.For<IServiceScopeFactory>(),
                null!,
                NullLogger<MediaReconciliationService>.Instance));
            Assert.Throws<ArgumentNullException>(() => new MediaReconciliationService(
                Substitute.For<IServiceScopeFactory>(),
                BuildConfiguration(),
                null!));
        });
    }

    private static IConfiguration BuildConfiguration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();
}
