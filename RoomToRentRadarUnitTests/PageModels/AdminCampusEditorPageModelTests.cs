using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US21 / T21.2 (AC2, AC4) — Unit tests for <see cref="AdminCampusEditorPageModel"/>.
/// </summary>
[TestFixture]
public class AdminCampusEditorPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private INavigationService _navigation = null!;
    private AdminCampusEditorPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _adminGateway = Substitute.For<IAdminGateway>();
        _navigation = Substitute.For<INavigationService>();
        _sut = new AdminCampusEditorPageModel(_adminGateway, _navigation);
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    [Test]
    public async Task InitializeAsync_LoadsCampusesAndAutoSelectsFirst()
    {
        var c1 = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 2);
        var c2 = SampleCampus("tnut", "TNUT", sortOrder: 2, version: 1);
        _adminGateway.ListAdminCampusesAsync(Arg.Any<CancellationToken>()).Returns([c2, c1]);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Campuses.Select(c => c.Id), Is.EqualTo(new[] { "ictu", "tnut" }));
            Assert.That(_sut.HasSelectedCampus, Is.True);
            Assert.That(_sut.SelectedCampusId, Is.EqualTo("ictu"));
        });
    }

    [Test]
    public async Task SaveCampusCommand_InvalidInputs_BlocksGatewayCall()
    {
        var c1 = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 2);
        _adminGateway.ListAdminCampusesAsync(Arg.Any<CancellationToken>()).Returns([c1]);
        await _sut.InitializeAsync();

        // Blank name
        _sut.NameInput = "   ";
        await _sut.SaveCampusCommand.ExecuteAsync(null);
        Assert.That(_sut.IsFeedbackError, Is.True);

        // Latitude out of range
        _sut.NameInput = "ICTU";
        _sut.LatitudeInput = "95.0";
        await _sut.SaveCampusCommand.ExecuteAsync(null);
        Assert.That(_sut.IsFeedbackError, Is.True);

        // Longitude out of range
        _sut.LatitudeInput = "21.5851";
        _sut.LongitudeInput = "-185.0";
        await _sut.SaveCampusCommand.ExecuteAsync(null);
        Assert.That(_sut.IsFeedbackError, Is.True);

        await _adminGateway.DidNotReceive().UpdateAdminCampusAsync(
            Arg.Any<string>(), Arg.Any<UpdateAdminCampusRequest>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SaveCampusCommand_ValidInput_UpdatesCampusAndVersion()
    {
        var initial = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 2);
        var updated = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 3, name: "ICTU Campus");

        _adminGateway.ListAdminCampusesAsync(Arg.Any<CancellationToken>()).Returns([initial]);
        _adminGateway.UpdateAdminCampusAsync("ictu", Arg.Any<UpdateAdminCampusRequest>(), 2, Arg.Any<CancellationToken>())
            .Returns(updated);

        await _sut.InitializeAsync();
        _sut.NameInput = "ICTU Campus";
        await _sut.SaveCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsFeedbackError, Is.False);
            Assert.That(_sut.EditingVersion, Is.EqualTo(3));
            Assert.That(_sut.Campuses.Single().Name, Is.EqualTo("ICTU Campus"));
            Assert.That(_sut.FeedbackMessage, Does.Contain("ICTU"));
        });
    }

    [Test]
    public async Task SaveCampusCommand_PreconditionFailed_SetsConcurrencyConflictAndReloads()
    {
        var initial = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 2);
        var latest = SampleCampus("ictu", "ICTU", sortOrder: 1, version: 5, name: "Latest ICTU");

        _adminGateway.ListAdminCampusesAsync(Arg.Any<CancellationToken>()).Returns([initial]);
        _adminGateway.UpdateAdminCampusAsync("ictu", Arg.Any<UpdateAdminCampusRequest>(), 2, Arg.Any<CancellationToken>())
            .Returns<AdminCampusDto>(_ => throw new ApiException(
                "Stale version", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH"));
        _adminGateway.GetAdminCampusAsync("ictu", Arg.Any<CancellationToken>()).Returns(latest);

        await _sut.InitializeAsync();
        await _sut.SaveCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsConcurrencyConflict, Is.True);
            Assert.That(_sut.IsFeedbackError, Is.True);
        });

        await _sut.ReloadSelectedCampusCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsConcurrencyConflict, Is.False);
            Assert.That(_sut.EditingVersion, Is.EqualTo(5));
            Assert.That(_sut.NameInput, Is.EqualTo("Latest ICTU"));
        });
    }

    private static AdminCampusDto SampleCampus(
        string id,
        string shortName,
        int sortOrder,
        long version,
        string? name = null) => new(
        Id: id,
        Name: name ?? $"{shortName} University",
        ShortName: shortName,
        Address: "Z115, Thai Nguyen",
        Latitude: 21.5851,
        Longitude: 105.8066,
        IsCoordinatesVerified: true,
        IsDefault: id == "ictu",
        SortOrder: sortOrder,
        UpdatedAtUtc: FixedNowUtc,
        Version: version);
}
