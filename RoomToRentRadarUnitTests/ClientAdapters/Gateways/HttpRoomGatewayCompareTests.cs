using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

[TestFixture]
public class HttpRoomGatewayCompareTests
{
    [Test]
    public async Task CompareRoomsAsync_BuildsCommaSeparatedQueryAndRewritesCoverUrls()
    {
        HttpRequestMessage? captured = null;
        var payload = new ComparisonDto(
            "ICTU",
            [
                new CompareRoomDto(
                    "room-1", "Room 1", "http://localhost:5000/media/r1.jpg", ListingStatus.Available,
                    2_000_000, 2_000_000, 22, RoomType.BoardingRoom, 0.8, [Amenity.Wifi], 3, true, 2_500_000,
                    new CompareRoomValueMetricsDto(
                        RentPerM2Vnd: 90_909,
                        EstimatedMonthlyCostPerM2Vnd: 113_636,
                        EstimatedMoveInCostVnd: 4_000_000,
                        MonthlyCostBreakdown: new MonthlyCostBreakdownDto(
                            MonthlyRentVnd: 2_000_000,
                            ElectricityPriceVndPerKwh: 3_500,
                            AssumedElectricityKwh: 100,
                            EstimatedElectricityVnd: 350_000,
                            WaterPriceVnd: null,
                            WaterPriceUnit: WaterPriceUnit.PerCubicMeter,
                            AssumedWaterCubicMeters: 4,
                            EstimatedWaterVnd: null,
                            InternetFeeVnd: 100_000,
                            ParkingFeeVnd: 50_000,
                            OtherFeesNote: null,
                            HasOtherFeesNote: false,
                            IsUtilityPricingComplete: false,
                            EstimatedMonthlyTotalVnd: 2_500_000))),
                new CompareRoomDto(
                    "room-2", "Room 2", null, ListingStatus.Rented,
                    1_800_000, 1_800_000, 20, RoomType.BoardingRoom, 1.1, [Amenity.Wifi, Amenity.AirConditioner], 2, false, 2_360_000)
            ]);

        var handler = new StubHttpMessageHandler(req =>
        {
            captured = req;
            var json = JsonSerializer.Serialize(payload, ApiResponseReader.JsonOptions);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://10.0.2.2:5000") };
        var sut = new HttpRoomGateway(client);

        var result = await sut.CompareRoomsAsync(["room-1", "room-2"], campusId: "ICTU");

        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(captured.RequestUri!.PathAndQuery, Is.EqualTo("/api/rooms/compare?ids=room-1,room-2&campusId=ICTU"));
            Assert.That(result.CampusId, Is.EqualTo("ICTU"));
            Assert.That(result.Rooms, Has.Count.EqualTo(2));
            Assert.That(result.Rooms[0].CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/r1.jpg"));
            Assert.That(result.Rooms[1].CoverThumbUrl, Is.Null);

            // BR-CPR-04: the additive value-metrics block survives JSON deserialization untouched.
            var metrics = result.Rooms[0].ValueMetrics;
            Assert.That(metrics, Is.Not.Null);
            Assert.That(metrics!.RentPerM2Vnd, Is.EqualTo(90_909));
            Assert.That(metrics.EstimatedMonthlyCostPerM2Vnd, Is.EqualTo(113_636));
            Assert.That(metrics.EstimatedMoveInCostVnd, Is.EqualTo(4_000_000));
            Assert.That(metrics.MonthlyCostBreakdown.MonthlyRentVnd, Is.EqualTo(2_000_000));
            Assert.That(metrics.MonthlyCostBreakdown.ElectricityPriceVndPerKwh, Is.EqualTo(3_500));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedElectricityKwh, Is.EqualTo(100));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedElectricityVnd, Is.EqualTo(350_000));
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
            Assert.That(metrics.MonthlyCostBreakdown.AssumedWaterCubicMeters, Is.EqualTo(4));
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedWaterVnd, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.InternetFeeVnd, Is.EqualTo(100_000));
            Assert.That(metrics.MonthlyCostBreakdown.ParkingFeeVnd, Is.EqualTo(50_000));
            Assert.That(metrics.MonthlyCostBreakdown.OtherFeesNote, Is.Null);
            Assert.That(metrics.MonthlyCostBreakdown.HasOtherFeesNote, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.IsUtilityPricingComplete, Is.False);
            Assert.That(metrics.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd, Is.EqualTo(2_500_000));

            // Backward compatibility: an older payload without valueMetrics deserializes it as null.
            Assert.That(result.Rooms[1].ValueMetrics, Is.Null);
        });
    }

    [Test]
    public async Task CompareRoomsAsync_WithoutCampusId_OmitsCampusQueryParam()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHttpMessageHandler(req =>
        {
            captured = req;
            var json = JsonSerializer.Serialize(new ComparisonDto("ICTU", []), ApiResponseReader.JsonOptions);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var sut = new HttpRoomGateway(client);

        await sut.CompareRoomsAsync(["a", "b"]);

        Assert.That(captured!.RequestUri!.PathAndQuery, Is.EqualTo("/api/rooms/compare?ids=a,b"));
    }

    [Test]
    public async Task CompareRoomsAsync_ServerReturns404_ThrowsApiExceptionRoomNotFound()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"errorCode\":\"ROOM_NOT_FOUND\",\"detail\":\"Missing\"}", Encoding.UTF8, "application/problem+json")
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var sut = new HttpRoomGateway(client);

        var ex = Assert.ThrowsAsync<ApiException>(async () => await sut.CompareRoomsAsync(["a", "missing"]));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        });
    }
}
