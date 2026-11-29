using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Bootstrap.DependencyInjection;

using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.IntegrationTests;

public class BootstrapSmokeTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RoomReaderResolution_ReusesRepositoryInstanceAndPreservesLifetime(bool useCosmos)
    {
        const string gateway = "https://localhost:8081";
        var key = Convert.ToBase64String(new byte[64]);
        using var client = useCosmos ? new CosmosClient(gateway, key) : null;
        using var context = client is null ? null : new CosmosDbContext(
            new CosmosDbOptions { AccountEndpoint = gateway, AuthKey = key }, client);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CosmosDb:AccountEndpoint"] = useCosmos ? gateway : "in-memory"
            })
            .Build();
        var services = new ServiceCollection();
        if (context is not null)
        {
            services.AddSingleton<ICosmosDbContext>(context);
        }
        services.AddRoomDetailServices(configuration);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();
        var firstReader = firstScope.ServiceProvider.GetRequiredService<IRoomReader>();
        var secondReader = secondScope.ServiceProvider.GetRequiredService<IRoomReader>();

        Assert.Multiple(() =>
        {
            Assert.That(firstReader, Is.SameAs(firstScope.ServiceProvider.GetRequiredService<IRoomRepository>()));
            Assert.That(secondReader, Is.SameAs(secondScope.ServiceProvider.GetRequiredService<IRoomRepository>()));
            Assert.That(ReferenceEquals(firstReader, secondReader), Is.EqualTo(!useCosmos));
        });
    }

    [Test]
    public void ProgramType_ShouldBeAccessibleForIntegrationTesting()
    {
        Assert.That(typeof(Program), Is.Not.Null);
    }

    [Test]
    public void AddOutboundAdapters_WhenJwtSecretMissing_ShouldFailOptionsValidation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "RoomToRentRadar.Api",
                ["Jwt:Audience"] = "RoomToRentRadar.Client"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
        {
            _ = provider.GetRequiredService<IOptions<JwtOptions>>().Value;
        });
    }

    [Test]
    public void AddOutboundAdapters_WhenRoutingBaseUrlUsesUnsupportedScheme_ShouldFailOptionsValidation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Routing:BaseUrl"] = "ftp://osrm.test/"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<RoutingOptions>>().Value);

        Assert.That(exception!.Failures, Does.Contain("Routing:BaseUrl must be an absolute HTTP(S) URL."));
    }

    [Test]
    public void AddOutboundAdapters_WhenRoutingBaseUrlHasPathWithoutTrailingSlash_ShouldPreservePathForRelativeRequests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Routing:BaseUrl"] = "https://osrm.test/custom-path"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider();
        var clientFactory = provider.GetRequiredService<IHttpClientFactory>();

        using var client = clientFactory.CreateClient("IRoutingProvider");

        Assert.That(client.BaseAddress, Is.EqualTo(new Uri("https://osrm.test/custom-path/")));
    }
}
