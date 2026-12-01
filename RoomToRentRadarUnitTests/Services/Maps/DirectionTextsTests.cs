using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>D10 & BR-DIR-01: localized direction texts, summaries, distances, and ETAs.</summary>
[TestFixture]
public class DirectionTextsTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    [Test]
    public void FormatDuration_FormatsMinutesAndHours()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DirectionTexts.FormatDuration(30, En), Is.EqualTo("1 min"));
            Assert.That(DirectionTexts.FormatDuration(360, En), Is.EqualTo("6 min"));
            Assert.That(DirectionTexts.FormatDuration(3900, En), Is.EqualTo("1 h 5 min"));
            Assert.That(DirectionTexts.FormatDuration(3600, Vi), Is.EqualTo("1 giờ"));
            Assert.That(DirectionTexts.FormatDuration(360, Vi), Is.EqualTo("6 phút"));
            Assert.That(DirectionTexts.FormatDuration(3900, Vi), Is.EqualTo("1 giờ 5 phút"));
        });
    }

    [Test]
    public void FormatDistance_FormatsMetersAndKilometers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DirectionTexts.FormatDistance(154, En), Is.EqualTo("150 m"));
            Assert.That(DirectionTexts.FormatDistance(2100, En), Is.EqualTo("2.1 km"));
            Assert.That(DirectionTexts.FormatDistance(2100, Vi), Is.EqualTo("2,1 km"));
            Assert.That(DirectionTexts.FormatDistance(45, En), Is.EqualTo("45 m"));
            Assert.That(DirectionTexts.FormatDistance(998, En), Is.EqualTo("1 km"));
            Assert.That(DirectionTexts.FormatDistance(62_400, En), Is.EqualTo("62.4 km"));
        });
    }

    [Test]
    public void FormatSummary_PicksTwoLongestDistinctNamedSegments_IgnoringHyphensAndNulls()
    {
        DirectionStepDto[] steps =
        [
            new(ManeuverType.Depart, "-", 1800, 180, 0, 1, null),
            new(ManeuverType.TurnLeft, "Quyết Thắng", 700, 70, 1, 2, null),
            new(ManeuverType.Continue, "Z115", 500, 50, 2, 3, null),
            new(ManeuverType.TurnRight, "Ngõ nhỏ", 100, 15, 3, 4, null),
            new(ManeuverType.KeepRight, "Z115", 600, 60, 4, 5, null), // Z115 total = 1100 > Quyết Thắng 700
            new(ManeuverType.Arrive, null, 0, 0, 5, 5, null)
        ];

        Assert.Multiple(() =>
        {
            Assert.That(DirectionTexts.FormatSummary(steps, En), Is.EqualTo("Fastest route, via Z115 and Quyết Thắng"));
            Assert.That(DirectionTexts.FormatSummary(steps, Vi), Is.EqualTo("Tuyến nhanh nhất, qua Z115 và Quyết Thắng"));
        });
    }

    [Test]
    public void FormatSummary_WithOneOrNoNamedSegments_FormatsCleanly()
    {
        DirectionStepDto[] one = [new(ManeuverType.Depart, "Z115", 400, 40, 0, 1, null)];
        DirectionStepDto[] none = [new(ManeuverType.Depart, "-", 400, 40, 0, 1, null)];

        Assert.Multiple(() =>
        {
            Assert.That(DirectionTexts.FormatSummary(one, En), Is.EqualTo("Fastest route, via Z115"));
            Assert.That(DirectionTexts.FormatSummary(none, En), Is.EqualTo("Fastest route"));
            Assert.That(DirectionTexts.FormatSummary(none, Vi), Is.EqualTo("Tuyến nhanh nhất"));
        });
    }

    [Test]
    public void FormatStepInstruction_AllManeuverTypes_ProduceLocalizedNonEmptyInstructions()
    {
        foreach (ManeuverType maneuver in Enum.GetValues<ManeuverType>())
        {
            var exit = maneuver == ManeuverType.EnterRoundabout ? 2 : (int?)null;
            var withStreet = new DirectionStepDto(maneuver, "Z115", 150, 20, 0, 1, exit);
            var withoutStreet = new DirectionStepDto(maneuver, "-", 150, 20, 0, 1, exit);

            foreach (var culture in new[] { En, Vi })
            {
                var textWith = DirectionTexts.FormatStepInstruction(withStreet, culture);
                var textWithout = DirectionTexts.FormatStepInstruction(withoutStreet, culture);

                Assert.Multiple(() =>
                {
                    Assert.That(textWith, Is.Not.Null.And.Not.Empty);
                    Assert.That(textWith, Does.Not.StartWith("["));
                    if (maneuver != ManeuverType.Arrive)
                    {
                        Assert.That(textWith, Does.Contain("Z115"), $"{maneuver} ({culture.Name})");
                    }

                    Assert.That(textWithout, Is.Not.Null.And.Not.Empty);
                    Assert.That(textWithout, Does.Not.StartWith("["));
                    Assert.That(textWithout, Does.Not.Contain("onto -").And.Not.Contain("vào -").And.Not.Contain("theo -"));
                });
            }
        }
    }

    [Test]
    public void FormatThenInstruction_AndArrivalTime_FormatCorrectly()
    {
        var turnLeft = new DirectionStepDto(ManeuverType.TurnLeft, "Z115", 200, 30, 1, 2, null);
        var now = new DateTimeOffset(2026, 11, 30, 14, 28, 0, TimeSpan.FromHours(7));

        Assert.Multiple(() =>
        {
            Assert.That(DirectionTexts.FormatThenInstruction(turnLeft, 200, En), Is.EqualTo("Then turn left onto Z115 in 200 m"));
            Assert.That(DirectionTexts.FormatThenInstruction(turnLeft, 200, Vi), Is.EqualTo("Sau đó rẽ trái vào Z115 sau 200 m"));
            Assert.That(DirectionTexts.FormatArrivalTime(now, 240, En), Is.EqualTo("Arrive 14:32"));
            Assert.That(DirectionTexts.FormatArrivalTime(now, 240, Vi), Is.EqualTo("Đến lúc 14:32"));
        });
    }
}
