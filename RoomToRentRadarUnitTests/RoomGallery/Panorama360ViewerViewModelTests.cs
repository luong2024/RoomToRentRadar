using Moq;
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
            Assert.That(vm.IsControlsEnabled, Is.False);
        });

        vm.SetDocumentReady(true);
        Assert.That(vm.IsControlsEnabled, Is.True);

        vm.NextPanoramaCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.CurrentIndex, Is.EqualTo(1));
            Assert.That(vm.CounterText, Is.EqualTo("360° (2 / 2)"));
            Assert.That(vm.ViewerHtml, Does.Contain("https://cdn.test/pano2.jpg"));
            Assert.That(vm.IsControlsEnabled, Is.False);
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

        vm.SetDocumentReady(true);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.IsViewerVisible, Is.False);
            Assert.That(vm.IsControlsEnabled, Is.False);
            Assert.That(vm.ViewerHtml, Is.Empty);
        });
    }

    [Test]
    public void SetPageActive_WhenPageDisappearsAndReappearsWithoutReloadingDocument_RestoresControlsEnabled()
    {
        var vm = new Panorama360ViewerViewModel(new PanoramaViewerHtmlBuilder(), new FakeNavigationService());
        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = new List<RoomPhotoModel>
            {
                new() { Id = "p1", Url = "https://cdn.test/pano1.jpg", Is360 = true }
            },
            [RoomGalleryViewModel.StartIndexQueryKey] = 0
        });

        // Document finishes loading while page is active.
        vm.SetDocumentReady(true);
        Assert.That(vm.IsControlsEnabled, Is.True);

        // Page disappears (controls disabled, document readiness preserved).
        vm.SetPageActive(false);
        Assert.That(vm.IsControlsEnabled, Is.False);

        // Page reappears without WebView reloading the document (controls restored).
        vm.SetPageActive(true);
        Assert.That(vm.IsControlsEnabled, Is.True);
    }

    [Test]
    public void RetryLoadCommand_WhenCalledAfterInitialError_RebuildsViewerHtmlAndClearsError()
    {
        var builderMock = new Mock<IPanoramaViewerHtmlBuilder>();
        builderMock
            .SetupSequence(b => b.IsValidImageUrl("https://cdn.test/pano.jpg"))
            .Returns(false)
            .Returns(true);
        builderMock
            .Setup(b => b.Build("https://cdn.test/pano.jpg", null))
            .Returns("<html>recovered</html>");

        var vm = new Panorama360ViewerViewModel(builderMock.Object, new FakeNavigationService());
        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = new List<RoomPhotoModel>
            {
                new() { Id = "p1", Url = "https://cdn.test/pano.jpg", Is360 = true }
            }
        });

        Assert.That(vm.HasError, Is.True);

        vm.RetryLoadCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.False);
            Assert.That(vm.IsViewerVisible, Is.True);
            Assert.That(vm.ViewerHtml, Is.EqualTo("<html>recovered</html>"));
        });
    }

    [Test]
    public void PanoramaViewerHtmlBuilder_SupportsNpotTexturesAndSeparateCanvas2DFallback()
    {
        var builder = new PanoramaViewerHtmlBuilder();
        var html = builder.Build("https://cdn.test/npot-4000x2000.jpg", "Main Room");

        Assert.Multiple(() =>
        {
            // NPOT-safe WebGL 1 texture wrap + shader wrapping + WebGL error check
            Assert.That(html, Does.Contain("gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE"));
            Assert.That(html, Does.Contain("gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE"));
            Assert.That(html, Does.Not.Contain("gl.REPEAT"));
            Assert.That(html, Does.Contain("fract(0.5 + lon / (2.0 * PI))"));
            Assert.That(html, Does.Contain("gl.getError() === gl.NO_ERROR"));

            // Separate 2D canvas fallback instead of reusing WebGL canvas
            Assert.That(html, Does.Contain("<canvas id=\"canvas2d\""));
            Assert.That(html, Does.Contain("canvas2d.getContext('2d')"));
            Assert.That(html, Does.Contain("if (!rendererReady)"));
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
