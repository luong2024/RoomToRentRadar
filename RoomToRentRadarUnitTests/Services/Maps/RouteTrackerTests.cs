using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>BR-DIR-04: route projection, turn steps, off-route streak, accuracy filter, loop guard, arrival.</summary>
[TestFixture]
public class RouteTrackerTests
{
    private const double MetersPerLat = 110_574.0;
    private const double BaseLat = 21.5850;
    private const double BaseLon = 105.8066;

    [Test]
    public void Update_AlongFirstSegment_UpdatesRemainingDistanceTimeAndNextTurn()
    {
        var route = BuildTwoTurnRoute(); // 0->200m North (Depart), 200m->400m East (TurnRight), Arrive
        var tracker = new RouteTracker(route, EndOf(route));

        // 100 m north along first step (midpoint of 200 m segment).
        var progress = tracker.Update(OffsetMeters(0, 100), accuracyMeters: 8);

        Assert.Multiple(() =>
        {
            Assert.That(progress.IsReadingIgnored, Is.False);
            Assert.That(progress.IsOffRoute, Is.False);
            Assert.That(progress.HasArrived, Is.False);
            Assert.That(progress.CurrentTurnStep!.Maneuver, Is.EqualTo(ManeuverType.TurnRight));
            Assert.That(progress.DistanceToNextTurnMeters, Is.InRange(95, 105));
            Assert.That(progress.FollowingStep!.Maneuver, Is.EqualTo(ManeuverType.Arrive));
            Assert.That(progress.FollowingStepDistanceMeters, Is.InRange(195, 205));
            Assert.That(progress.RemainingDistanceMeters, Is.InRange(295, 305));
            Assert.That(progress.RemainingDurationSeconds, Is.InRange(43, 47));
        });
    }

    [Test]
    public void Update_AdvancesToSecondStep_ShowsArriveNextAndClearsFollowingStep()
    {
        var route = BuildTwoTurnRoute();
        var tracker = new RouteTracker(route, EndOf(route));

        tracker.Update(OffsetMeters(0, 190));
        var progress = tracker.Update(OffsetMeters(50, 200));

        Assert.Multiple(() =>
        {
            Assert.That(progress.SegmentIndex, Is.EqualTo(1));
            Assert.That(progress.CurrentTurnStep!.Maneuver, Is.EqualTo(ManeuverType.Arrive));
            Assert.That(progress.DistanceToNextTurnMeters, Is.InRange(145, 155));
            Assert.That(progress.FollowingStep, Is.Null);
            Assert.That(progress.RemainingDistanceMeters, Is.InRange(145, 155));
        });
    }

    [Test]
    public void Update_AccuracyWorseThan50Meters_IsDiscardedWithoutTriggeringOffRoute()
    {
        var route = BuildTwoTurnRoute();
        var tracker = new RouteTracker(route, EndOf(route));
        var initial = tracker.Update(OffsetMeters(0, 50), accuracyMeters: 10);

        for (var i = 0; i < 4; i++)
        {
            var ignored = tracker.Update(OffsetMeters(500, 50), accuracyMeters: 51);
            Assert.Multiple(() =>
            {
                Assert.That(ignored.IsReadingIgnored, Is.True);
                Assert.That(ignored.IsOffRoute, Is.False);
                Assert.That(ignored.RemainingDistanceMeters, Is.EqualTo(initial.RemainingDistanceMeters));
            });
        }
    }

    [Test]
    public void Update_OffRouteMoreThan50Meters_RequiresThreeConsecutiveReadingsAndResetsWhenBackOnRoute()
    {
        var route = BuildTwoTurnRoute();
        var tracker = new RouteTracker(route, EndOf(route));
        tracker.Update(OffsetMeters(0, 40));

        Assert.That(tracker.Update(OffsetMeters(65, 40)).IsOffRoute, Is.False);
        Assert.That(tracker.Update(OffsetMeters(65, 50)).IsOffRoute, Is.False);

        // Returning within 50 m resets the consecutive counter.
        Assert.That(tracker.Update(OffsetMeters(40, 60)).IsOffRoute, Is.False);

        Assert.That(tracker.Update(OffsetMeters(70, 70)).IsOffRoute, Is.False);
        Assert.That(tracker.Update(OffsetMeters(70, 80)).IsOffRoute, Is.False);
        Assert.That(tracker.Update(OffsetMeters(70, 90)).IsOffRoute, Is.True);
    }

    [Test]
    public void Update_Within30MetersOfDestination_MarksArrived()
    {
        var route = BuildTwoTurnRoute();
        var tracker = new RouteTracker(route, EndOf(route));

        var progress = tracker.Update(OffsetMeters(175, 200), accuracyMeters: 5);

        Assert.Multiple(() =>
        {
            Assert.That(progress.HasArrived, Is.True);
            Assert.That(progress.IsOffRoute, Is.False);
            Assert.That(progress.RemainingDistanceMeters, Is.EqualTo(0));
            Assert.That(progress.RemainingDurationSeconds, Is.EqualTo(0));
            Assert.That(progress.CurrentTurnStep!.Maneuver, Is.EqualTo(ManeuverType.Arrive));
            Assert.That(progress.FollowingStep, Is.Null);
        });
    }

    [Test]
    public void Update_LoopingRouteNearItself_DoesNotJumpAheadToReturnLegOrBackToStart()
    {
        // Route walks North 60 m (seg 0), loops East 30 m (seg 1), South 60 m (seg 2), East 20 m (seg 3).
        // Seg 2 runs parallel to seg 0, 30 m apart: being at (5, 30) is closer to seg 0 than seg 2 (25 m),
        // while (25, 30) early on must NOT skip seg 1 and jump straight to seg 2.
        GeoPoint[] path =
        [
            OffsetMeters(0, 0),
            OffsetMeters(0, 60),
            OffsetMeters(30, 60),
            OffsetMeters(30, 0),
            OffsetMeters(50, 0)
        ];
        var totalMeters = 170;
        var route = new DirectionsDto(
            TravelMode.Walking,
            false,
            50,
            totalMeters,
            120,
            path.Select(p => new GeoPointDto(p.Latitude, p.Longitude)).ToArray(),
            [
                new DirectionStepDto(ManeuverType.Depart, "A", 60, 42, 0, 1, null),
                new DirectionStepDto(ManeuverType.TurnRight, "B", 30, 21, 1, 2, null),
                new DirectionStepDto(ManeuverType.TurnRight, "C", 60, 42, 2, 3, null),
                new DirectionStepDto(ManeuverType.TurnLeft, "D", 20, 15, 3, 4, null),
                new DirectionStepDto(ManeuverType.Arrive, "D", 0, 0, 4, 4, null)
            ]);
        var tracker = new RouteTracker(route, EndOf(route));

        // Near seg 0, even 20 m east (10 m away from return seg 2, 20 m from seg 0 -> wait: test closer to seg 2 while on seg 0).
        // Put user at (20, 30) at the very start of guidance: within 50 m of seg 0 (20 m away), closer to seg 2 (10 m),
        // but seg 2 is 90+ m along the loop while seg 0 is at distance 0 m. Must stay on seg 0.
        var atStart = tracker.Update(OffsetMeters(20, 30));
        Assert.That(atStart.SegmentIndex, Is.EqualTo(0));

        // Walk cleanly around the loop to seg 2, then approach (10, 20) near seg 0: must NOT jump backward to seg 0.
        tracker.Update(OffsetMeters(15, 60));
        var onReturnLeg = tracker.Update(OffsetMeters(30, 30));
        Assert.That(onReturnLeg.SegmentIndex, Is.EqualTo(2));

        var stillForward = tracker.Update(OffsetMeters(10, 20));
        Assert.That(stillForward.SegmentIndex, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Update_SingleStepFallbackRoute_TracksWithoutCrashing()
    {
        var route = new DirectionsDto(
            TravelMode.Motorbike,
            true,
            1000,
            1000,
            120,
            [PointDto(0, 0), PointDto(0, 1000)],
            [new DirectionStepDto(ManeuverType.Depart, null, 1000, 120, 0, 1, null)]);
        var tracker = new RouteTracker(route, EndOf(route));

        var progress = tracker.Update(OffsetMeters(0, 400));

        Assert.Multiple(() =>
        {
            Assert.That(progress.IsOffRoute, Is.False);
            Assert.That(progress.HasArrived, Is.False);
            Assert.That(progress.RemainingDistanceMeters, Is.InRange(590, 610));
            Assert.That(progress.CurrentTurnStep!.Maneuver, Is.EqualTo(ManeuverType.Depart));
            Assert.That(progress.FollowingStep, Is.Null);
        });
    }

    private static DirectionsDto BuildTwoTurnRoute() => new(
        TravelMode.Motorbike,
        false,
        282,
        400,
        60,
        [PointDto(0, 0), PointDto(0, 200), PointDto(200, 200)],
        [
            new DirectionStepDto(ManeuverType.Depart, "Đường A", 200, 30, 0, 1, null),
            new DirectionStepDto(ManeuverType.TurnRight, "Đường Z115", 200, 30, 1, 2, null),
            new DirectionStepDto(ManeuverType.Arrive, "Đường Z115", 0, 0, 2, 2, null)
        ]);

    private static GeoPoint OffsetMeters(double eastMeters, double northMeters)
    {
        var metersPerLon = 111_320.0 * Math.Cos(BaseLat * Math.PI / 180.0);
        return new GeoPoint(BaseLat + northMeters / MetersPerLat, BaseLon + eastMeters / metersPerLon);
    }

    private static GeoPointDto PointDto(double eastMeters, double northMeters)
    {
        var p = OffsetMeters(eastMeters, northMeters);
        return new GeoPointDto(p.Latitude, p.Longitude);
    }

    private static GeoPoint EndOf(DirectionsDto dto) => new(dto.Path[^1].Latitude, dto.Path[^1].Longitude);
}
