using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;
using RoomToRentRadar.ViewModels.RoomGallery;

namespace RoomToRentRadarUnitTests.RoomGallery;

[TestFixture]
public class Panorama360ViewerViewModelTests
{
    [Test]
    public void ApplyQueryAttributes_AC2_BuildsPanoramaHtmlAndSwitchesBetweenMultiple360Photos()
    {
        var vm = new Panorama360ViewerViewModel(new PanoramaViewerHtmlBuilder(), new FakeNavigationService());
        var panoramas = new List<RoomPhotoModel>
        {
            new() { Id = "p1", Url = "https://cdn.test/pano1.jpg", Is360 = true, Caption = "Living room 360" },
            new() { Id = "p2", Url = "https://cdn.test/pano2.jpg", Is360 = true, Caption = "Bedroom 360" }
        };

        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = panoramas,
            [RoomGalleryViewModel.StartIndexQueryKey] = 0,
            [RoomGalleryViewModel.RoomTitleQueryKey] = "ICTU Studio"
        });

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.False);
            Assert.That(vm.IsViewerVisible, Is.True);
            Assert.That(vm.HasMultiplePanoramas, Is.True);
            Assert.That(vm.CounterText, Is.EqualTo("360° (1 / 2)"));
            Assert.That(vm.ViewerHtml, Does.Contain("https://cdn.test/pano1.jpg"));
            Assert.That(vm.ViewerHtml, Does.Contain("Living room 360"));
        });

        vm.NextPanoramaCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentIndex, Is.EqualTo(1));
            Assert.That(vm.CounterText, Is.EqualTo("360° (2 / 2)"));
            Assert.That(vm.ViewerHtml, Does.Contain("https://cdn.test/pano2.jpg"));
        });
    }

    [Test]
    public void ApplyQueryAttributes_WhenUrlIsInvalidOrUnsafeScheme_ShowsErrorInsteadOfRenderingHtml()
    {
        var vm = new Panorama360ViewerViewModel(new PanoramaViewerHtmlBuilder(), new FakeNavigationService());
        var badPhotos = new List<RoomPhotoModel>
        {
            new() { Id = "bad", Url = "javascript:alert(1)", Is360 = true }
        };

        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = badPhotos,
            [RoomGalleryViewModel.StartIndexQueryKey] = 0
        });

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.IsViewerVisible, Is.False);
            Assert.That(vm.ViewerHtml, Is.Empty);
        });
    }

    [Test]
    public void PanoramaViewerHtmlBuilder_RejectsNonHttpUrls()
    {
        var builder = new PanoramaViewerHtmlBuilder();

        Assert.Multiple(() =>
        {
            Assert.That(builder.IsValidImageUrl("https://cdn.test/360.jpg"), Is.True);
            Assert.That(builder.IsValidImageUrl("http://localhost:49966/360.jpg"), Is.True);
            Assert.That(builder.IsValidImageUrl("file:///etc/passwd"), Is.False);
            Assert.That(builder.IsValidImageUrl("javascript:alert(1)"), Is.False);
            Assert.Throws<ArgumentException>(() => builder.Build("javascript:alert(1)"));
        });
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Task GoToAsync(string route) => Task.CompletedTask;

        public Task GoToAsync(string route, IDictionary<string, object> parameters) => Task.CompletedTask;

        public void OpenFlyout()
        {
        }
    }
}
