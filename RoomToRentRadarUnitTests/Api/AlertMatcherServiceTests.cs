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
}
