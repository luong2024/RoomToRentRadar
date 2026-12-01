using NUnit.Framework;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

[TestFixture]
public class SheetDragTests
{
    [TestCase(-SheetDrag.ThresholdDips, SheetDragResult.Up)]
    [TestCase(-400.0, SheetDragResult.Up)]
    [TestCase(-SheetDrag.ThresholdDips + 1, SheetDragResult.Stay)]
    [TestCase(0.0, SheetDragResult.Stay)]
    [TestCase(SheetDrag.ThresholdDips - 1, SheetDragResult.Stay)]
    [TestCase(SheetDrag.ThresholdDips, SheetDragResult.Down)]
    [TestCase(400.0, SheetDragResult.Down)]
    [TestCase(double.NaN, SheetDragResult.Stay)]
    public void Decide_DragDistance_ReturnsWhereTheSheetGoes(double totalY, SheetDragResult expected) =>
        Assert.That(SheetDrag.Decide(totalY), Is.EqualTo(expected));
}
