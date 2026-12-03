using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using RoomToRentRadar.Api.BackgroundJobs;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Infrastructure.Adapters.Events;
using RoomToRentRadar.Infrastructure.Adapters.Push;
using RoomToRentRadar.Ports.Inbound.UseCases.Alerts;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class AlertMatcherServiceTests
{
    [Test]
    public async Task ExecuteAsync_ConsumesListingPublishedEventsAndDispatchesMatchUseCase()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        var services = new ServiceCollection();
        services.AddScoped(_ => matchUseCase);
        services.AddScoped(_ => sweepUseCase);
        using var provider = services.BuildServiceProvider();

        var channel = new ChannelDomainEventPublisher();
        var settings = new PushSettings { MatcherEnabled = true, MatcherSweepIntervalMinutes = 60 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await service.StartAsync(cts.Token);

        await channel.PublishListingPublishedAsync(new ListingPublished("room-42", DateTime.UtcNow), cts.Token);

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && matchUseCase.ReceivedCalls().Count() == 0)
        {
            await Task.Delay(25, cts.Token);
        }

        await service.StopAsync(CancellationToken.None);

        await matchUseCase.Received(1).ExecuteAsync("room-42", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_MatcherDisabled_DoesNotReadEventsOrSweep()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        using var provider = BuildProvider(matchUseCase, sweepUseCase);

        var channel = new ChannelDomainEventPublisher();
        var settings = new PushSettings { MatcherEnabled = false, MatcherSweepIntervalMinutes = 5 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await channel.PublishListingPublishedAsync(new ListingPublished("room-ignored", DateTime.UtcNow));
        await Task.Delay(50);
        await service.StopAsync(CancellationToken.None);

        await matchUseCase.DidNotReceiveWithAnyArgs().ExecuteAsync(default!, default);
        await sweepUseCase.DidNotReceiveWithAnyArgs().ExecuteAsync(default);
    }

    [Test]
    public async Task ExecuteAsync_WhenOneRoomThrows_ContinuesProcessingSubsequentEvents()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        var secondProcessed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        matchUseCase.ExecuteAsync("room-bad", Arg.Any<CancellationToken>())
            .Returns<int>(_ => throw new InvalidOperationException("boom"));
        matchUseCase.ExecuteAsync("room-good", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                secondProcessed.TrySetResult(true);
                return 1;
            });

        using var provider = BuildProvider(matchUseCase, sweepUseCase);
        var channel = new ChannelDomainEventPublisher();
        var settings = new PushSettings { MatcherEnabled = true, MatcherSweepIntervalMinutes = 60 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await channel.PublishListingPublishedAsync(new ListingPublished("room-bad", DateTime.UtcNow));
        await channel.PublishListingPublishedAsync(new ListingPublished("room-good", DateTime.UtcNow));

        await secondProcessed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        await matchUseCase.Received(1).ExecuteAsync("room-good", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_SlowRoomDoesNotBlockNextPublishedEvent()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        var room1Entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRoom1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var room2Completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        matchUseCase.ExecuteAsync("room-slow", Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                room1Entered.TrySetResult(true);
                await releaseRoom1.Task;
                return 1;
            });
        matchUseCase.ExecuteAsync("room-fast", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                room2Completed.TrySetResult(true);
                return 1;
            });

        using var provider = BuildProvider(matchUseCase, sweepUseCase);
        var channel = new ChannelDomainEventPublisher();
        var settings = new PushSettings { MatcherEnabled = true, MatcherSweepIntervalMinutes = 60 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await channel.PublishListingPublishedAsync(new ListingPublished("room-slow", DateTime.UtcNow));
        await room1Entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await channel.PublishListingPublishedAsync(new ListingPublished("room-fast", DateTime.UtcNow));
        await room2Completed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        releaseRoom1.TrySetResult(true);
        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_DuplicateInFlightRoom_DeduplicatesConcurrentDispatch()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        matchUseCase.ExecuteAsync("room-dup", Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                Interlocked.Increment(ref callCount);
                entered.TrySetResult(true);
                await release.Task;
                return 1;
            });

        using var provider = BuildProvider(matchUseCase, sweepUseCase);
        var channel = new ChannelDomainEventPublisher();
        var settings = new PushSettings { MatcherEnabled = true, MatcherSweepIntervalMinutes = 60 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance);

        await service.StartAsync(CancellationToken.None);
        await channel.PublishListingPublishedAsync(new ListingPublished("room-dup", DateTime.UtcNow));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await channel.PublishListingPublishedAsync(new ListingPublished("room-dup", DateTime.UtcNow));
        await Task.Delay(50);
        Assert.That(Volatile.Read(ref callCount), Is.EqualTo(1));

        release.TrySetResult(true);
        await service.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task ExecuteAsync_PeriodicTimerTick_InvokesSweepUseCase()
    {
        var matchUseCase = Substitute.For<IMatchListingAlertsUseCase>();
        var sweepUseCase = Substitute.For<ISweepPublishedListingAlertsUseCase>();
        var swept = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sweepUseCase.ExecuteAsync(Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                swept.TrySetResult(true);
                return 2;
            });

        using var provider = BuildProvider(matchUseCase, sweepUseCase);
        var channel = new ChannelDomainEventPublisher();
        var timeProvider = new ManualTimerTimeProvider();
        var settings = new PushSettings { MatcherEnabled = true, MatcherSweepIntervalMinutes = 5 };
        var service = new AlertMatcherService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            channel,
            settings,
            NullLogger<AlertMatcherService>.Instance,
            timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerRegisteredAsync(TimeSpan.FromSeconds(2));
        timeProvider.TriggerTick();

        await swept.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await service.StopAsync(CancellationToken.None);

        await sweepUseCase.Received(1).ExecuteAsync(Arg.Any<CancellationToken>());
    }

    private static ServiceProvider BuildProvider(
        IMatchListingAlertsUseCase matchUseCase,
        ISweepPublishedListingAlertsUseCase sweepUseCase)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => matchUseCase);
        services.AddScoped(_ => sweepUseCase);
        return services.BuildServiceProvider();
    }

    private sealed class ManualTimerTimeProvider : TimeProvider
    {
        private readonly TaskCompletionSource<ManualTimer> _timerRegistered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ManualTimer? _timer;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer = new ManualTimer(callback, state);
            _timerRegistered.TrySetResult(_timer);
            return _timer;
        }

        public Task WaitForTimerRegisteredAsync(TimeSpan timeout) => _timerRegistered.Task.WaitAsync(timeout);

        public void TriggerTick() => _timer?.Fire();

        private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
        {
            public void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
