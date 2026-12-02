using Microsoft.Extensions.DependencyInjection;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Infrastructure.DependencyInjection;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.ViewModels.RoomDetails;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavouritesDependencyInjectionTests
{
    [Test]
    public void AddMobileFeatures_RegistersSharedCoordinatorAndPerViewCache()
    {
        var services = new ServiceCollection();
        services.AddMobileFeatures();

        Assert.Multiple(() =>
        {
            Assert.That(services.Single(item => item.ServiceType == typeof(IFavouritesCoordinator)).Lifetime,
                Is.EqualTo(ServiceLifetime.Singleton));
            Assert.That(services.Single(item => item.ServiceType == typeof(FavouritesCache)).Lifetime,
                Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(item => item.ServiceType == typeof(FavouritesListStore)).Lifetime,
                Is.EqualTo(ServiceLifetime.Transient));
            Assert.That(services.Single(item => item.ServiceType == typeof(IFavouritesService)).ImplementationType,
                Is.EqualTo(typeof(FavouritesService)));
            Assert.That(services.Single(item => item.ServiceType == typeof(IFavouriteIdsReader)).Lifetime,
                Is.EqualTo(ServiceLifetime.Transient));
        });
    }

    [Test]
    public void AddMobileInfrastructure_RegistersDeleteCapabilityAlongsideSharedApiClient()
    {
        var services = new ServiceCollection();
        services.AddMobileInfrastructure();

        Assert.Multiple(() =>
        {
            Assert.That(services.Single(item => item.ServiceType == typeof(IApiClient)).Lifetime,
                Is.EqualTo(ServiceLifetime.Singleton));
            Assert.That(services.Single(item => item.ServiceType == typeof(IDeleteApiClient)).Lifetime,
                Is.EqualTo(ServiceLifetime.Singleton));
        });
    }

    [Test]
    public void AddMobileFeatures_WithRequiredDependencies_ResolvesBothFavouriteViewModels()
    {
        var services = new ServiceCollection();
        services.AddMobileFeatures();
        services.AddSingleton(Mock.Of<IAuthenticationSessionService>());
        services.AddSingleton(Mock.Of<IErrorHandler>());
        services.AddSingleton(Mock.Of<INavigationService>());
        services.AddSingleton(Mock.Of<IRoomListingsService>());
        services.AddSingleton(Mock.Of<IRoomDetailService>());
        services.AddSingleton(Mock.Of<IFavouritesService>());
        services.AddSingleton(Mock.Of<IFavoriteFeedbackService>());
        using var provider = services.BuildServiceProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<RoomListingsViewModel>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<RoomDetailViewModel>(), Is.Not.Null);
        });
    }
}
