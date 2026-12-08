using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Infrastructure;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Routing;
using RoomToRentRadar.Infrastructure.Adapters.Security;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class InfrastructureSecurityAndConfigTests
{
    [Test]
    public void AddInfrastructure_DefaultCall_RegistersRealGoogleIdTokenVerifierAdapter()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();

        var descriptor = services.Single(d => d.ServiceType == typeof(IGoogleIdTokenVerifierPort));
        Assert.That(descriptor.ImplementationType, Is.EqualTo(typeof(GoogleIdTokenVerifierAdapter)));
    }

    [Test]
    public void AddInfrastructure_ExplicitMockTrue_RegistersMockGoogleIdTokenVerifierAdapter()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(useMockGoogleAuth: true);

        var descriptor = services.Single(d => d.ServiceType == typeof(IGoogleIdTokenVerifierPort));
        Assert.That(descriptor.ImplementationType, Is.EqualTo(typeof(MockGoogleIdTokenVerifierAdapter)));
    }

    [Test]
    public void AddInfrastructure_DefaultCall_RegistersRealOpenRouteServiceAdapter()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure();
        using var provider = services.BuildServiceProvider();

        var port = provider.GetRequiredService<ITravelTimePort>();
        Assert.That(port, Is.TypeOf<OpenRouteServiceTravelTimeAdapter>());
    }

    [Test]
    public void AddInfrastructure_ExplicitMockRoutingTrue_RegistersMockTravelTimeAdapter()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(useMockRouting: true);
        using var provider = services.BuildServiceProvider();

        var port = provider.GetRequiredService<ITravelTimePort>();
        Assert.That(port, Is.TypeOf<MockTravelTimeAdapter>());
    }
}
