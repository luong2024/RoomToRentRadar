using System.Net.Http.Json;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Configurations;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Context;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Bootstrap.DependencyInjection;

namespace RoomToRentRadar.IntegrationTests;

public class BootstrapSmokeTests
{
    [Test]
    public void RoomSearch_ResolvesWithProductionRegistrations()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CosmosDb:AccountEndpoint"] = "https://localhost:8081",
            ["CosmosDb:AuthKey"] = Convert.ToBase64String(new byte[64])
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationUseCases().AddOutboundAdapters(config).AddRoomDetailServices(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider;
        Assert.That(scoped.GetRequiredService<ICampusRepository>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<ICacheService>(), Is.Not.Null);
        Assert.That(scoped.GetRequiredService<ISearchRoomsUseCase>(), Is.Not.Null);
        Assert.That(ActivatorUtilities.CreateInstance<RoomListingsController>(scoped), Is.Not.Null);
    }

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
    public async Task SpatialSearch_WithConfiguredAdapter_ReturnsItsPagination()
    {
        using var factory = new AuthWebApplicationFactory();
        factory.SpatialSearch.TotalCount = 3;
        using var client = factory.CreateClient();
        var request = new SpatialRoomSearchRequestDto
        {
            PolygonCoordinates = [new(0, 0), new(0, .01), new(.01, 0)],
            PageIndex = 3,
            PageSize = 2
        };

        using var response = await client.PostAsJsonAsync("/api/v1/rooms/spatial-search", request);

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PagedResult<SpatialRoomSearchResultDto>>();
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.Items, Is.Empty);
            Assert.That(result.Page, Is.EqualTo(3));
            Assert.That(result.PageSize, Is.EqualTo(2));
            Assert.That(result.TotalCount, Is.EqualTo(3));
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

    [Test]
    public void AddOutboundAdapters_InDevelopmentWithInMemoryProvider_ResolvesInMemoryListingImageStorage()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ListingImageStorage:Provider"] = "InMemory"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(Environments.Development));
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var first = scope1.ServiceProvider.GetRequiredService<IListingImageStorageService>();
        var second = scope2.ServiceProvider.GetRequiredService<IListingImageStorageService>();

        Assert.That(first, Is.TypeOf<InMemoryListingImageStorageService>());
        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void AddOutboundAdapters_InDevelopmentWithExplicitConnectionString_ResolvesAzureBlobListingImageStorage()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ListingImageStorage:Provider"] = "InMemory",
                ["ListingImageStorage:ConnectionString"] = "UseDevelopmentStorage=true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(Environments.Development));
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var resolved = scope.ServiceProvider.GetRequiredService<IListingImageStorageService>();

        Assert.That(resolved, Is.TypeOf<ListingImageStorageService>());
    }

    [Test]
    public void AddOutboundAdapters_InProductionWithoutConnectionString_FailsClosedOnResolve()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ListingImageStorage:Provider"] = "InMemory"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(Environments.Production));
        services.AddOutboundAdapters(configuration);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.Throws<InvalidOperationException>(() =>
            _ = scope.ServiceProvider.GetRequiredService<IListingImageStorageService>());
    }

    [Test]
    public void ListingServices_ResolveWithProductionDiAndFailFastWhenDivisionCatalogMissing()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CosmosDb:AccountEndpoint"] = "in-memory",
            ["CosmosDb:DatabaseName"] = "BootstrapTestDb",
            ["ListingImageStorage:Provider"] = "InMemory",
            ["Jwt:Issuer"] = AuthWebApplicationFactory.TestIssuer,
            ["Jwt:Audience"] = AuthWebApplicationFactory.TestAudience,
            ["Jwt:Secret"] = AuthWebApplicationFactory.TestJwtSecret
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new StubHostEnvironment(Environments.Development));
        services.AddApplicationUseCases()
            .AddOutboundAdapters(config)
            .AddRoomDetailServices(config);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true
        });
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider;

        Assert.Multiple(() =>
        {
            Assert.That(scoped.GetRequiredService<IAdministrativeDivisionCatalog>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<ICreateListingUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IUpdateListingUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IGetLandlordListingDetailUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IGetRoomDetailsUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<RoomDetailsMapper>(), Is.Not.Null);
            Assert.That(ActivatorUtilities.CreateInstance<LandlordListingsController>(scoped), Is.Not.Null);
        });

        // Removing IAdministrativeDivisionCatalog must fail fast when resolving dependent services.
        services.RemoveAll<IAdministrativeDivisionCatalog>();
        using var brokenProvider = services.BuildServiceProvider();
        using var brokenScope = brokenProvider.CreateScope();
        var broken = brokenScope.ServiceProvider;

        Assert.Multiple(() =>
        {
            Assert.Throws<InvalidOperationException>(() => _ = broken.GetRequiredService<ICreateListingUseCase>());
            Assert.Throws<InvalidOperationException>(() => _ = broken.GetRequiredService<IUpdateListingUseCase>());
            Assert.Throws<InvalidOperationException>(() => _ = broken.GetRequiredService<IGetLandlordListingDetailUseCase>());
            Assert.Throws<InvalidOperationException>(() => _ = broken.GetRequiredService<RoomDetailsMapper>());
        });
    }

    [Test]
    public void DepositPaymentServices_ResolveInSandboxModeAndRejectProductionEndpoints()
    {
        var sandboxConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CosmosDb:AccountEndpoint"] = "in-memory",
            ["CosmosDb:DatabaseName"] = "BootstrapTestDb",
            ["Jwt:Issuer"] = AuthWebApplicationFactory.TestIssuer,
            ["Jwt:Audience"] = AuthWebApplicationFactory.TestAudience,
            ["Jwt:Secret"] = AuthWebApplicationFactory.TestJwtSecret,
            ["DepositPayment:Enabled"] = "true",
            ["DepositPayment:Environment"] = "Sandbox",
            ["DepositPayment:Provider"] = "MoMo",
            ["DepositPayment:PartnerCode"] = "SANDBOX_PARTNER",
            ["DepositPayment:AccessKey"] = "SANDBOX_ACCESS",
            ["DepositPayment:SecretKey"] = "SANDBOX_SECRET",
            ["DepositPayment:CreatePaymentUrl"] = "https://test-payment.momo.vn/v2/gateway/api/create",
            ["DepositPayment:QueryTransactionUrl"] = "https://test-payment.momo.vn/v2/gateway/api/query",
            ["DepositPayment:RedirectUrl"] = "https://sandbox.local/return",
            ["DepositPayment:IpnUrl"] = "https://sandbox.local/api/v1/payments/momo/webhook"
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplicationUseCases()
            .AddOutboundAdapters(sandboxConfig)
            .AddRoomDetailServices(sandboxConfig)
            .AddDepositPaymentFeature(sandboxConfig);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider;

        Assert.Multiple(() =>
        {
            Assert.That(scoped.GetRequiredService<ICreateDepositTransactionUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IGetDepositTransactionUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IProcessDepositWebhookUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IReconcileDepositTransactionUseCase>(), Is.Not.Null);
            Assert.That(scoped.GetRequiredService<IReconcilePendingDepositsUseCase>(), Is.Not.Null);
            Assert.That(ActivatorUtilities.CreateInstance<DepositsController>(scoped), Is.Not.Null);
            Assert.That(ActivatorUtilities.CreateInstance<PaymentWebhooksController>(scoped), Is.Not.Null);
        });

        var productionConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CosmosDb:AccountEndpoint"] = "in-memory",
            ["DepositPayment:Enabled"] = "false",
            ["DepositPayment:Environment"] = "Production",
            ["DepositPayment:CreatePaymentUrl"] = "https://payment.momo.vn/v2/gateway/api/create",
            ["DepositPayment:QueryTransactionUrl"] = "https://payment.momo.vn/v2/gateway/api/query"
        }).Build();

        var prodServices = new ServiceCollection();
        prodServices.AddLogging();
        prodServices.AddDepositPaymentFeature(productionConfig);
        using var prodProvider = prodServices.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() =>
            _ = prodProvider.GetRequiredService<IOptions<RoomToRentRadar.Adapters.Outbound.Payments.DepositPaymentOptions>>().Value);
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "RoomToRentRadar.Bootstrap";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
