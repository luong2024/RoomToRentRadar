using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Commute;
using RoomToRentRadar.Api.Services.Landlord;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US09 / T09.1 — service thời gian di chuyển, adapter Google Distance Matrix và cache.</summary>
public class CommuteServiceTests
{
    private const string ListingId = "room-commute";

    [Theory]
    [InlineData(0, 1, 2, 1)]
    [InlineData(3, 6, 13, 38)]
    [InlineData(1.2, 3, 7, 15)]
    public void TravelTimeEstimator_MatchesMauiHaversineHelper(double km, int motorbike, int bus, int walk)
    {
        TravelTimeEstimator.MotorbikeMinutes(km).Should().Be(motorbike);
        TravelTimeEstimator.BusMinutes(km).Should().Be(bus);
        TravelTimeEstimator.WalkMinutes(km).Should().Be(walk);
    }

    [Fact]
    public void ParseFirstElement_Ok_ReturnsKmAndMinutes()
    {
        using var json = JsonDocument.Parse("""
            {"status":"OK","rows":[{"elements":[{"status":"OK","distance":{"value":2450},"duration":{"value":390}}]}]}
            """);

        var result = GoogleDistanceMatrixRoutingService.ParseFirstElement(json.RootElement);

        result.Should().NotBeNull();
        result!.Value.DistanceKm.Should().BeApproximately(2.45, 0.0001);
        result.Value.Minutes.Should().Be(7);
    }

    [Theory]
    [InlineData("""{"status":"REQUEST_DENIED","rows":[]}""")]
    [InlineData("""{"status":"OK","rows":[{"elements":[{"status":"ZERO_RESULTS"}]}]}""")]
    [InlineData("""{"status":"OK","rows":[]}""")]
    public void ParseFirstElement_NotOk_ReturnsNull(string body)
    {
        using var json = JsonDocument.Parse(body);

        GoogleDistanceMatrixRoutingService.ParseFirstElement(json.RootElement).Should().BeNull();
    }

    [Fact]
    public async Task GoogleRouting_WithoutApiKey_ReturnsNullWithoutCallingNetwork()
    {
        var service = new GoogleDistanceMatrixRoutingService(
            new HttpClient(new ThrowingHandler()),
            Options.Create(new RoutingOptions()));

        var route = await service.GetRouteAsync(new GeoCoordinate(21.59, 105.81), new GeoCoordinate(21.585, 105.8066));

        route.Should().BeNull();
    }

    [Fact]
    public async Task GoogleRouting_CallsModesInParallel_AndEstimatesFailedOptionalModes()
    {
        var handler = new ModeHandler(mode => mode switch
        {
            "driving" => Json("""{"status":"OK","rows":[{"elements":[{"status":"OK","distance":{"value":3000},"duration":{"value":420}}]}]}"""),
            "transit" => Json("""{"status":"OK","rows":[{"elements":[{"status":"ZERO_RESULTS"}]}]}"""),
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError)
        });
        var service = new GoogleDistanceMatrixRoutingService(
            new HttpClient(handler),
            Options.Create(new RoutingOptions { GoogleMapsApiKey = "test-key" }));

        var route = await service.GetRouteAsync(new GeoCoordinate(21.59, 105.81), new GeoCoordinate(21.585, 105.8066));

        handler.MaxConcurrent.Should().Be(3);
        route.Should().Be(new RouteEstimate(
            3,
            7,
            TravelTimeEstimator.BusMinutes(3),
            TravelTimeEstimator.WalkMinutes(3)));
    }

    [Fact]
    public async Task GoogleRouting_DrivingHasNoRoute_ReturnsNull()
    {
        var handler = new ModeHandler(_ => Json("""{"status":"OK","rows":[{"elements":[{"status":"NOT_FOUND"}]}]}"""));
        var service = new GoogleDistanceMatrixRoutingService(
            new HttpClient(handler),
            Options.Create(new RoutingOptions { GoogleMapsApiKey = "test-key" }));

        (await service.GetRouteAsync(new GeoCoordinate(21.59, 105.81), new GeoCoordinate(21.585, 105.8066)))
            .Should().BeNull();
    }

    [Theory]
    [InlineData(ListingModerationStatus.PendingReview, ListingAvailabilityStatus.PendingReview)]
    [InlineData(ListingModerationStatus.Rejected, ListingAvailabilityStatus.Rejected)]
    [InlineData(ListingModerationStatus.Approved, ListingAvailabilityStatus.Archived)]
    public async Task GetEstimate_ListingNotPublic_ReturnsNull(string moderationStatus, string status)
    {
        var service = CreateService(new StubRoutingService(null), moderationStatus, status);

        (await service.GetEstimateAsync(ListingId, null)).Should().BeNull();
    }

    [Fact]
    public async Task GetEstimate_RentedButApprovedListing_StillReturnsEstimate()
    {
        var service = CreateService(new StubRoutingService(null), ListingModerationStatus.Approved, ListingAvailabilityStatus.Rented);

        (await service.GetEstimateAsync(ListingId, null)).Should().NotBeNull();
    }

    [Fact]
    public async Task CachedRouting_CachesSuccessfulRouteOnly()
    {
        var inner = new StubRoutingService(new RouteEstimate(2.5, 6, 12, 30));
        var cached = new CachedRoutingService(inner, new MemoryCache(new MemoryCacheOptions()), Options.Create(new RoutingOptions()));
        var from = new GeoCoordinate(21.59, 105.81);
        var to = new GeoCoordinate(21.585, 105.8066);

        await cached.GetRouteAsync(from, to);
        var second = await cached.GetRouteAsync(from, to);

        second.Should().Be(new RouteEstimate(2.5, 6, 12, 30));
        inner.Calls.Should().Be(1);

        inner.Result = null;
        var other = new GeoCoordinate(21.60, 105.82);
        await cached.GetRouteAsync(other, to);
        await cached.GetRouteAsync(other, to);
        inner.Calls.Should().Be(3);
    }

    [Fact]
    public async Task GetEstimate_RoutingAvailable_UsesRoadRoute()
    {
        var service = CreateService(new StubRoutingService(new RouteEstimate(2.8, 7, 15, 35)));

        var dto = await service.GetEstimateAsync(ListingId, CampusIds.Default);

        dto.Should().NotBeNull();
        dto!.ListingId.Should().Be(ListingId);
        dto.CampusId.Should().Be(CampusIds.Default);
        dto.CampusName.Should().Be("Cổng chính ICTU (Z115)");
        dto.MotorbikeMinutes.Should().Be(7);
        dto.BusMinutes.Should().Be(15);
        dto.WalkMinutes.Should().Be(35);
        dto.RouteDistanceKm.Should().Be(2.8);
        dto.IsFallbackStraightLine.Should().BeFalse();
        dto.StraightLineKm.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task GetEstimate_RoutingReturnsNull_FallsBackToStraightLine()
    {
        var service = CreateService(new StubRoutingService(null));

        var dto = await service.GetEstimateAsync(ListingId, null);

        dto!.IsFallbackStraightLine.Should().BeTrue();
        dto.CampusId.Should().Be(CampusIds.Default);
        dto.RouteDistanceKm.Should().Be(dto.StraightLineKm);
        dto.MotorbikeMinutes.Should().Be(TravelTimeEstimator.MotorbikeMinutes(dto.StraightLineKm));
        dto.BusMinutes.Should().Be(TravelTimeEstimator.BusMinutes(dto.StraightLineKm));
        dto.WalkMinutes.Should().Be(TravelTimeEstimator.WalkMinutes(dto.StraightLineKm));
    }

    [Fact]
    public async Task GetEstimate_RoutingThrows_FallsBackToStraightLine()
    {
        var service = CreateService(new StubRoutingService(null) { Error = new HttpRequestException("quota") });

        var dto = await service.GetEstimateAsync(ListingId, CampusIds.TnuCenter);

        dto!.IsFallbackStraightLine.Should().BeTrue();
        dto.CampusId.Should().Be(CampusIds.TnuCenter);
        dto.CampusName.Should().Be("Đại học Thái Nguyên (Trung tâm)");
    }

    [Fact]
    public async Task GetEstimate_SwitchingCampus_ChangesStraightLineDistance()
    {
        var service = CreateService(new StubRoutingService(null));

        var main = await service.GetEstimateAsync(ListingId, CampusIds.Default);
        var tuaf = await service.GetEstimateAsync(ListingId, CampusIds.TuafMain);

        tuaf!.CampusId.Should().Be(CampusIds.TuafMain);
        tuaf.StraightLineKm.Should().NotBe(main!.StraightLineKm);
    }

    [Fact]
    public async Task GetEstimate_UnknownCampus_ThrowsValidation()
    {
        var service = CreateService(new StubRoutingService(null));

        var act = () => service.GetEstimateAsync(ListingId, "hanoi");

        (await act.Should().ThrowAsync<RequestValidationException>())
            .Which.Errors.Should().ContainKey("campusId");
    }

    [Fact]
    public async Task GetEstimate_UnknownListing_ReturnsNull()
    {
        var service = CreateService(new StubRoutingService(null));

        (await service.GetEstimateAsync("room-missing", null)).Should().BeNull();
    }

    [Fact]
    public void CampusLocations_ContainsAllMauiCampuses()
    {
        // 4 điểm MAUI T09.2 + đủ 9 trường Thái Nguyên (US18 / T18.1).
        CampusLocations.All.Select(c => c.Id).Should().BeEquivalentTo(
            CampusIds.Universities.Concat([CampusIds.IctuDorm, CampusIds.TnuCenter]));
    }

    private static HttpResponseMessage Json(string body) =>
        new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private static CommuteService CreateService(
        IRoutingService routing,
        string moderationStatus = ListingModerationStatus.Approved,
        string status = ListingAvailabilityStatus.Available)
    {
        var listing = new ListingDocument
        {
            Id = ListingId,
            ModerationStatus = moderationStatus,
            Status = status,
            Location = new GeoJsonPoint { Coordinates = [105.8100, 21.5900] }
        };
        return new CommuteService(
            new InMemoryListingRepository([listing]),
            routing,
            NullLogger<CommuteService>.Instance);
    }

    private sealed class StubRoutingService(RouteEstimate? result) : IRoutingService
    {
        public RouteEstimate? Result { get; set; } = result;
        public Exception? Error { get; init; }
        public int Calls { get; private set; }

        public Task<RouteEstimate?> GetRouteAsync(GeoCoordinate origin, GeoCoordinate destination, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Error is null ? Task.FromResult(Result) : Task.FromException<RouteEstimate?>(Error);
        }
    }

    /// <summary>Trả lời theo <c>mode</c>; giữ request tới khi đủ 3 request đồng thời (tối đa 2s) để đo việc gọi song song.</summary>
    private sealed class ModeHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private readonly TaskCompletionSource _allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _gate = new();
        private int _inFlight;

        public int MaxConcurrent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var inFlight = Interlocked.Increment(ref _inFlight);
            lock (_gate)
            {
                MaxConcurrent = Math.Max(MaxConcurrent, inFlight);
            }

            if (inFlight >= 3)
            {
                _allArrived.TrySetResult();
            }

            try
            {
                await Task.WhenAny(_allArrived.Task, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken));
                var query = request.RequestUri!.Query;
                var mode = new[] { "driving", "walking", "transit" }.First(m => query.Contains($"mode={m}", StringComparison.Ordinal));
                return respond(mode);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Không được gọi mạng khi chưa có API key.");
    }
}
