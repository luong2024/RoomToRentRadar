using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>T16.3: sentiment pin tier wiring and map legend state on MapPageModel (US16 AC3).</summary>
public partial class MapPageModelTests
{
    [Test]
    public async Task Results_PropagateRatingTierToMapPins()
    {
        var rooms = new[]
        {
            Room("r-high", 2_500_000, 21.585, 105.806) with { AverageRating = 4.6, ReviewCount = 5, RatingTier = RatingTier.High },
            Room("r-med", 2_000_000, 21.587, 105.808) with { AverageRating = 3.2, ReviewCount = 2, RatingTier = RatingTier.Medium },
            Room("r-low", 1_500_000, 21.589, 105.810) with { AverageRating = 1.9, ReviewCount = 3, RatingTier = RatingTier.Low },
            Room("r-none", 1_800_000, 21.591, 105.812)
        };
        _answer = _ => Task.FromResult(Rooms(rooms));

        await OpenAsync();

        Assert.That(_model.Scene.Pins.Select(p => (p.RoomId, p.RatingTier)), Is.EqualTo(new[]
        {
            ("r-high", RatingTier.High),
            ("r-med", RatingTier.Medium),
            ("r-low", RatingTier.Low),
            ("r-none", RatingTier.Unrated)
        }));
    }

    [Test]
    public async Task ToggleLegendCommand_TogglesExpandedState()
    {
        await OpenAsync();
        Assert.That(_model.IsLegendExpanded, Is.False);

        _model.ToggleLegendCommand.Execute(null);
        Assert.That(_model.IsLegendExpanded, Is.True);

        _model.ToggleLegendCommand.Execute(null);
        Assert.That(_model.IsLegendExpanded, Is.False);
    }

    [Test]
    public async Task ShowMapLegend_HidesWhenDrawingOrOpeningPreview()
    {
        await OpenWithRoomsAsync();
        Assert.That(_model.ShowMapLegend, Is.True);

        await TapPinAsync("a");
        Assert.Multiple(() =>
        {
            Assert.That(_model.Panel, Is.EqualTo(MapPanel.Preview));
            Assert.That(_model.ShowMapLegend, Is.False);
        });

        _model.CloseRoomCommand.Execute(null);
        Assert.That(_model.ShowMapLegend, Is.True);

        _model.StartDrawingCommand.Execute(null);
        Assert.That(_model.ShowMapLegend, Is.False);
    }

    [Test]
    public async Task ShowMapLegend_IsHiddenForGuests()
    {
        _session.CurrentRole.Returns((string?)null);
        await _model.InitializeAsync();

        Assert.That(_model.ShowMapLegend, Is.False);
    }

    [Test]
    public async Task ShowMapLegend_HidesWhenDirecting()
    {
        await OpenWithRoomsAsync();
        Assert.That(_model.ShowMapLegend, Is.True);

        await TapPinAsync("a");
        await _model.StartDirectionsCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_model.Scene.Route, Is.Not.Null);
            Assert.That(_model.ShowMapLegend, Is.False);
        });
    }
}
