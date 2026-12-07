using Microsoft.Extensions.DependencyInjection;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomDetails;
using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadarUnitTests.RoomGallery;

[TestFixture]
public class PhotoGalleryViewerViewModelTests
{
    [Test]
    public void ApplyQueryAttributes_OpensAtSelectedIndexAndUpdatesCounterAndCaption()
    {
        var vm = new PhotoGalleryViewerViewModel(new FakeNavigationService());
        var photos = new List<RoomPhotoModel>
        {
            new() { Id = "p1", Url = "https://cdn.test/p1.jpg", Caption = "Entrance" },
            new() { Id = "p2", Url = "https://cdn.test/p2.jpg", Caption = "Balcony", Is360 = true },
            new() { Id = "p3", Url = "https://cdn.test/p3.jpg", Caption = "Kitchen" }
        };

        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = photos,
            [RoomGalleryViewModel.StartIndexQueryKey] = 1,
            [RoomGalleryViewModel.RoomTitleQueryKey] = "Studio Z115"
        });

        Assert.Multiple(() =>
        {
            Assert.That(vm.RoomTitle, Is.EqualTo("Studio Z115"));
            Assert.That(vm.CurrentIndex, Is.EqualTo(1));
            Assert.That(vm.CounterText, Is.EqualTo("2 / 3"));
            Assert.That(vm.CurrentPhoto?.Id, Is.EqualTo("p2"));
            Assert.That(vm.CurrentCaption, Is.EqualTo("Balcony"));
            Assert.That(vm.IsCurrentPhoto360, Is.True);
        });
    }

    [Test]
    public async Task Open360ViewerAndCloseCommands_NavigateToPanoramaViewerAndBack()
    {
        var navigation = new FakeNavigationService();
        var vm = new PhotoGalleryViewerViewModel(navigation);
        var photos = new List<RoomPhotoModel>
        {
            new() { Id = "std", Url = "https://cdn.test/std.jpg", Is360 = false },
            new() { Id = "pano", Url = "https://cdn.test/pano.jpg", Is360 = true }
        };

        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = photos,
            [RoomGalleryViewModel.StartIndexQueryKey] = 1,
            [RoomGalleryViewModel.RoomTitleQueryKey] = "Studio Z115"
        });

        await vm.Open360ViewerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.NavigatedRoutes, Is.EqualTo(new[] { AppRoutes.PanoramaViewer }));
            var passedPanoramas = navigation.LastParameters?[RoomGalleryViewModel.PhotosQueryKey] as List<RoomPhotoModel>;
            Assert.That(passedPanoramas, Has.Count.EqualTo(1));
            Assert.That(passedPanoramas![0].Id, Is.EqualTo("pano"));
        });

        await vm.CloseCommand.ExecuteAsync(null);
        Assert.That(navigation.NavigatedRoutes[^1], Is.EqualTo(".."));
    }

    [Test]
    public void ServiceProvider_ResolvesGalleryViewModelsAndInjectsRoomGalleryViewModelIntoRoomDetailViewModel()
    {
        var services = new ServiceCollection();
        services.AddSingleton<INavigationService, FakeNavigationService>();
        services.AddSingleton<IPanoramaViewerHtmlBuilder, PanoramaViewerHtmlBuilder>();
        services.AddSingleton(Mock.Of<IRoomGalleryService>());
        services.AddSingleton(Mock.Of<IRoomDetailService>());
        services.AddSingleton(Mock.Of<IErrorHandler>());
        services.AddSingleton(Mock.Of<IAuthenticationSessionService>());
        services.AddSingleton(Mock.Of<IFavouritesCoordinator>());
        services.AddSingleton(Mock.Of<IFavouriteIdsReader>());
        services.AddTransient<RoomGalleryViewModel>();
        services.AddTransient<PhotoGalleryViewerViewModel>();
        services.AddTransient<Panorama360ViewerViewModel>();
        services.AddTransient<RoomDetailViewModel>();

        using var provider = services.BuildServiceProvider();

        var galleryVm = provider.GetRequiredService<RoomGalleryViewModel>();
        var photoViewerVm = provider.GetRequiredService<PhotoGalleryViewerViewModel>();
        var panoramaVm = provider.GetRequiredService<Panorama360ViewerViewModel>();
        var detailVm = provider.GetRequiredService<RoomDetailViewModel>();

        Assert.Multiple(() =>
        {
            Assert.That(galleryVm, Is.Not.Null);
            Assert.That(photoViewerVm, Is.Not.Null);
            Assert.That(panoramaVm, Is.Not.Null);
            Assert.That(detailVm.Gallery, Is.Not.Null);
        });
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public List<string> NavigatedRoutes { get; } = [];

        public IDictionary<string, object>? LastParameters { get; private set; }

        public Task GoToAsync(string route)
        {
            NavigatedRoutes.Add(route);
            LastParameters = null;
            return Task.CompletedTask;
        }

        public Task GoToAsync(string route, IDictionary<string, object> parameters)
        {
            NavigatedRoutes.Add(route);
            LastParameters = parameters;
            return Task.CompletedTask;
        }

        public void OpenFlyout()
        {
        }
    }
}
