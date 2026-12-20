using NSubstitute;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class LocationPermissionFlowAndCampusDefaultsTests
{
    private ILocationService _location = null!;
    private InMemoryPreferencesStore _preferences = null!;

    [SetUp]
    public void SetUp()
    {
        _location = Substitute.For<ILocationService>();
        _preferences = new InMemoryPreferencesStore();
    }

    [Test]
    public void CampusDefaults_IctuPosition_MatchesIctuCoordinates()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CampusDefaults.IctuLatitude, Is.EqualTo(21.5851));
            Assert.That(CampusDefaults.IctuLongitude, Is.EqualTo(105.8066));
            Assert.That(CampusDefaults.IctuPosition, Is.EqualTo(new GeoPoint(21.5851, 105.8066)));
            Assert.That(ListingEditorPageModel.DefaultCampusPosition, Is.EqualTo(CampusDefaults.IctuPosition));
        });
    }

    [Test]
    public async Task RequestAsync_WhenGranted_RecordsAskedKeyAndReturnsGrantedWithoutSettings()
    {
        _location.RequestAsync().Returns(true);

        var result = await LocationPermissionFlow.RequestAsync(_location, _preferences);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsGranted, Is.True);
            Assert.That(result.ShouldOpenSettings, Is.False);
            Assert.That(result.Cancelled, Is.False);
            Assert.That(_preferences.GetString(LocationPermissionFlow.LocationAskedKey), Is.EqualTo("1"));
        });
    }

    [Test]
    public async Task RequestAsync_FirstRefusal_RecordsAskedKeyAndDoesNotRequireSettings()
    {
        _location.RequestAsync().Returns(false);
        _location.ShouldShowRationale().Returns(false, false);

        var result = await LocationPermissionFlow.RequestAsync(_location, _preferences);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsGranted, Is.False);
            Assert.That(result.ShouldOpenSettings, Is.False);
            Assert.That(result.Cancelled, Is.False);
            Assert.That(_preferences.GetString(LocationPermissionFlow.LocationAskedKey), Is.EqualTo("1"));
        });
    }

    [Test]
    public async Task RequestAsync_PreviouslyAskedAndNoRationale_ReturnsShouldOpenSettingsTrue()
    {
        LocationPermissionFlow.MarkAsked(_preferences);
        _location.RequestAsync().Returns(false);
        _location.ShouldShowRationale().Returns(false, false);

        var result = await LocationPermissionFlow.RequestAsync(_location, _preferences);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsGranted, Is.False);
            Assert.That(result.ShouldOpenSettings, Is.True);
            Assert.That(result.Cancelled, Is.False);
        });
    }

    [Test]
    public async Task RequestAsync_RequirePreciseTrue_WhenCoarseOnly_ReturnsNotGrantedAndChecksSettings()
    {
        LocationPermissionFlow.MarkAsked(_preferences);
        _location.RequestAsync().Returns(true);
        _location.IsPreciseGrantedAsync().Returns(false);
        _location.ShouldShowRationale().Returns(false, false);

        var result = await LocationPermissionFlow.RequestAsync(_location, _preferences, requirePrecise: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsGranted, Is.False);
            Assert.That(result.ShouldOpenSettings, Is.True);
            Assert.That(result.Cancelled, Is.False);
        });
    }

    [Test]
    public async Task RequestAsync_WhenShouldContinueBecomesFalseMidDialog_ReturnsCancelledWithoutCheckingRationaleAfter()
    {
        LocationPermissionFlow.MarkAsked(_preferences);
        var active = true;
        _location.RequestAsync().Returns(_ =>
        {
            active = false;
            return Task.FromResult(false);
        });
        _location.IsPreciseGrantedAsync().Returns(false);
        _location.ShouldShowRationale().Returns(false);

        var result = await LocationPermissionFlow.RequestAsync(
            _location,
            _preferences,
            requirePrecise: true,
            shouldContinue: () => active);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsGranted, Is.False);
            Assert.That(result.ShouldOpenSettings, Is.False);
            Assert.That(result.Cancelled, Is.True);
        });
        _location.Received(1).ShouldShowRationale();
    }

    [Test]
    public void PageModels_DoNotHardcodeIctuCoordinatesOrLocationAskedKey()
    {
        var repoRoot = FindRepoRoot();
        var files = new[]
        {
            Path.Combine(repoRoot, "RoomToRentRadar", "PageModels", "MapPageModel.cs"),
            Path.Combine(repoRoot, "RoomToRentRadar", "PageModels", "DirectionsPageModel.cs"),
            Path.Combine(repoRoot, "RoomToRentRadar", "PageModels", "ListingEditorPageModel.cs"),
            Path.Combine(repoRoot, "RoomToRentRadar", "PageModels", "RoomDetailPageModel.cs"),
            Path.Combine(repoRoot, "RoomToRentRadar", "Services", "Listings", "DebugListingGatewaySandbox.cs"),
            Path.Combine(repoRoot, "RoomToRentRadar", "Services", "Media", "DebugRoomGallerySource.cs")
        };

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            if (text.Contains("21.5851", StringComparison.Ordinal)
                || text.Contains("105.8066", StringComparison.Ordinal)
                || text.Contains("map.locationAsked", StringComparison.Ordinal))
            {
                offenders.Add(Path.GetRelativePath(repoRoot, file));
            }
        }

        Assert.That(offenders, Is.Empty);
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "RoomToRentRadar.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate RoomToRentRadar.slnx.");
    }
}
