using RoomToRentRadar.Helpers;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class RoomDetailAmenitiesViewModelTests
{
    private static readonly Guid ListingId = Guid.Parse("0d7e5a52-6f65-4f0b-9a5e-2f6c2f4d8a11");
    private const double ListingLat = 10.703;
    private const double ListingLng = 106.703;
    private static readonly DateTime FetchedAt = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    [TestCase(0d, 0d)]
    [TestCase(double.NaN, 106.703)]
    [TestCase(91d, 106.703)]
    [TestCase(10.703, 181d)]
    public async Task Initialize_WithoutUsableCoordinates_KeepsSectionHiddenAndDoesNotCallApi(
        double lat,
        double lng)
    {
        var client = new FakeAmenitiesClient();
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, lat, lng);
        await Task.Yield();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Hidden));
            Assert.That(viewModel.IsSectionVisible, Is.False);
            Assert.That(client.Calls, Is.Empty);
        });
    }

    [Test]
    public void NewViewModel_StartsHidden()
    {
        var viewModel = new RoomDetailAmenitiesViewModel(new FakeAmenitiesClient());

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Hidden));
            Assert.That(viewModel.Groups, Is.Empty);
            Assert.That(viewModel.HasAttribution, Is.False);
        });
    }

    [Test]
    public async Task Initialize_WithUsableCoordinates_LoadsGroupedAmenitiesWithApproximateDistances()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(
                Group(AmenityCategory.Education, 3d,
                    Item("Trường ĐH Bách Khoa", AmenityCategory.Education, 0.3)),
                Group(AmenityCategory.Shopping, 1d,
                    Item("WinMart+", AmenityCategory.Shopping, 1.24),
                    Item("Chợ Bến Thành", AmenityCategory.Shopping, 0.85)),
                Group(AmenityCategory.Transport, 1.5d),
                Group(AmenityCategory.Healthcare, 3d),
                Group(AmenityCategory.Administration, 2d),
                Group(AmenityCategory.FoodLeisure, 1d))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Content));
            Assert.That(viewModel.IsSectionVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.IsLoadingVisible, Is.False);
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].ListingId, Is.EqualTo(ListingId));
            Assert.That(
                viewModel.Groups.Select(group => group.Title),
                Is.EqualTo(new[] { "Giáo dục", "Mua sắm" }));
            Assert.That(viewModel.Groups[0].Items[0].DisplayText,
                Is.EqualTo("Trường ĐH Bách Khoa • ~300 m"));
            Assert.That(viewModel.Groups[1].Items[0].DisplayText,
                Is.EqualTo("WinMart+ • ~1,2 km"));
            Assert.That(viewModel.Groups[1].Items[1].DisplayText,
                Is.EqualTo("Chợ Bến Thành • ~850 m"));
            Assert.That(viewModel.Groups[0].Items[0].AccessibilityText,
                Is.EqualTo("Trường ĐH Bách Khoa, khoảng cách 300 m"));
            Assert.That(viewModel.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(viewModel.HasAttribution, Is.True);
            Assert.That(viewModel.IsStaleNoteVisible, Is.False);
            Assert.That(viewModel.IsEmptyVisible, Is.False);
            Assert.That(viewModel.IsUnavailableVisible, Is.False);
        });
    }

    [Test]
    public async Task LoadedContent_MapsAllSixGroupTitles()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(
                Group(AmenityCategory.Education, 3d, Item("ĐH", AmenityCategory.Education, 0.5)),
                Group(AmenityCategory.Shopping, 1d, Item("Siêu thị", AmenityCategory.Shopping, 0.4)),
                Group(AmenityCategory.Transport, 1.5d, Item("Bến xe buýt", AmenityCategory.Transport, 0.2)),
                Group(AmenityCategory.Healthcare, 3d, Item("Nhà thuốc", AmenityCategory.Healthcare, 0.6)),
                Group(AmenityCategory.Administration, 2d, Item("UBND phường", AmenityCategory.Administration, 1.1)),
                Group(AmenityCategory.FoodLeisure, 1d, Item("Quán cà phê", AmenityCategory.FoodLeisure, 0.7)))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(
            viewModel.Groups.Select(group => group.Title),
            Is.EqualTo(new[]
            {
                "Giáo dục", "Mua sắm", "Giao thông", "Y tế", "Hành chính & an ninh", "Ăn uống & giải trí"
            }));
    }

    [Test]
    public async Task EmptyGroups_ShowEmptyStateWithServedRadiusRange()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(
                Group(AmenityCategory.Education, 3d),
                Group(AmenityCategory.Shopping, 1d),
                Group(AmenityCategory.FoodLeisure, 1d))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Empty));
            Assert.That(viewModel.IsEmptyVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.Groups, Is.Empty);
            Assert.That(viewModel.StatusMessage, Is.EqualTo(
                "Không tìm thấy tiện ích nào trong bán kính 1–3 km."));
        });
    }

    [Test]
    public async Task StaleResponse_ShowsStaleNoteOnlyWithContent()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(
                stale: true,
                Group(AmenityCategory.Education, 3d, Item("ĐH", AmenityCategory.Education, 1.5)))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Content));
            Assert.That(viewModel.IsStaleNoteVisible, Is.True);
        });
    }

    [Test]
    public async Task Unavailable_ShowsRetryAndSucceedsOnRetry()
    {
        var client = new FakeAmenitiesClient
        {
            Result = new AmenitiesFetchResult(
                AmenitiesFetchOutcome.Found,
                new NearbyAmenitiesResponse(FetchedAt, false, true, "Powered by Google",
                    [Group(AmenityCategory.Education, 3d)]))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Unavailable));
            Assert.That(viewModel.IsUnavailableVisible, Is.True);
            Assert.That(viewModel.IsSectionVisible, Is.True);
            Assert.That(viewModel.Groups, Is.Empty);
            Assert.That(viewModel.StatusMessage, Does.Contain("thử lại"));
        });

        client.Result = FoundResult(
            Group(AmenityCategory.Education, 3d, Item("ĐH", AmenityCategory.Education, 0.9)));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Content));
            Assert.That(viewModel.Groups, Has.Count.EqualTo(1));
            Assert.That(client.Calls, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task NotFound_HidesTheSection()
    {
        var client = new FakeAmenitiesClient
        {
            Result = new AmenitiesFetchResult(AmenitiesFetchOutcome.NotFound, null)
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Hidden));
            Assert.That(viewModel.IsSectionVisible, Is.False);
        });
    }

    [Test]
    public async Task MissingCoordinates_HidesTheSection()
    {
        var client = new FakeAmenitiesClient
        {
            Result = new AmenitiesFetchResult(AmenitiesFetchOutcome.MissingCoordinates, null)
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Hidden));
    }

    [Test]
    public async Task RateLimited_ShowsRetryMessageWithDelay()
    {
        var client = new FakeAmenitiesClient
        {
            Result = new AmenitiesFetchResult(
                AmenitiesFetchOutcome.RateLimited,
                null,
                TimeSpan.FromSeconds(30))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Unavailable));
            Assert.That(viewModel.StatusMessage, Does.Contain("30 giây"));
        });
    }

    [Test]
    public async Task RequestException_ShowsUnavailableState()
    {
        var client = new FakeAmenitiesClient { Exception = new HttpRequestException("network down") };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Unavailable));
            Assert.That(viewModel.Groups, Is.Empty);
        });
    }

    [Test]
    public async Task Initialize_SameListingAfterContent_DoesNotRequestAgain()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(Group(AmenityCategory.Education, 3d,
                Item("ĐH", AmenityCategory.Education, 0.5)))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);
        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await Task.Yield();

        Assert.That(client.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Initialize_SameListingAfterUnavailable_RetriesTheLoad()
    {
        var client = new FakeAmenitiesClient
        {
            Result = new AmenitiesFetchResult(
                AmenitiesFetchOutcome.Found,
                new NearbyAmenitiesResponse(FetchedAt, false, true, "Powered by Google", []))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);
        Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Unavailable));

        client.Result = FoundResult(Group(AmenityCategory.Education, 3d,
            Item("ĐH", AmenityCategory.Education, 0.5)));

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailAmenitiesState.Content));
        });
    }

    [Test]
    public async Task Initialize_NewListing_ReplacesTheContent()
    {
        var client = new FakeAmenitiesClient
        {
            Result = FoundResult(Group(AmenityCategory.Education, 3d,
                Item("ĐH", AmenityCategory.Education, 0.5)))
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        var otherListingId = Guid.NewGuid();
        viewModel.Initialize(otherListingId, ListingLat, ListingLng);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(client.Calls[1].ListingId, Is.EqualTo(otherListingId));
        });
    }

    [Test]
    public async Task Cancel_StopsTheInFlightRequest()
    {
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeAmenitiesClient
        {
            Handler = async (_, cancellationToken) =>
            {
                requestStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return FoundResult();
            }
        };
        var viewModel = new RoomDetailAmenitiesViewModel(client);

        viewModel.Initialize(ListingId, ListingLat, ListingLng);
        await requestStarted.Task;

        viewModel.Cancel();

        Assert.That(client.Calls[0].CancellationToken.IsCancellationRequested, Is.True);
    }

    private static AmenitiesFetchResult FoundResult(params AmenityGroupDto[] groups)
        => FoundResult(stale: false, groups);

    private static AmenitiesFetchResult FoundResult(bool stale, params AmenityGroupDto[] groups)
        => new(
            AmenitiesFetchOutcome.Found,
            new NearbyAmenitiesResponse(FetchedAt, stale, false, "Powered by Google", groups));

    private static AmenityGroupDto Group(
        AmenityCategory category,
        double radiusKm,
        params NearbyAmenityDto[] items)
        => new(category, radiusKm, items);

    private static NearbyAmenityDto Item(string name, AmenityCategory category, double distanceKm)
        => new(
            Guid.NewGuid().ToString("N"),
            name,
            category,
            ListingLat,
            ListingLng,
            distanceKm,
            null,
            null);

    // A valid listing starts the load inside Initialize, so the test awaits the
    // auto-started execution instead of invoking the command a second time.
    private static Task AwaitAutoStartedLoadAsync(RoomDetailAmenitiesViewModel viewModel)
    {
        var executionTask = viewModel.LoadCommand.ExecutionTask;

        Assert.That(executionTask, Is.Not.Null, "A valid listing should start the load automatically.");

        return executionTask!;
    }

    private sealed class FakeAmenitiesClient : IAmenitiesApiClient
    {
        public Func<Guid, CancellationToken, Task<AmenitiesFetchResult>>? Handler { get; set; }

        public AmenitiesFetchResult? Result { get; set; }

        public Exception? Exception { get; set; }

        public List<Call> Calls { get; } = [];

        public Task<AmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new Call(listingId, cancellationToken));

            if (Handler is { } handler)
            {
                return handler(listingId, cancellationToken);
            }

            return Exception is { } exception
                ? Task.FromException<AmenitiesFetchResult>(exception)
                : Task.FromResult(Result!);
        }

        public Task<AmenitiesFetchResult> GetForAreaAsync(
            double lat,
            double lng,
            IReadOnlyList<AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The detail section does not use the area endpoint.");

        public sealed record Call(Guid ListingId, CancellationToken CancellationToken);
    }
}

[TestFixture]
public class AmenityDistanceFormatterTests
{
    [TestCase(0.3, "~300 m")]
    [TestCase(0.85, "~850 m")]
    [TestCase(0.999, "~999 m")]
    [TestCase(1d, "~1,0 km")]
    [TestCase(1.24, "~1,2 km")]
    [TestCase(2.06, "~2,1 km")]
    [TestCase(12.34, "~12,3 km")]
    public void Format_UsesMetresBelowOneKilometreAndOneDecimalKilometresAbove(
        double distanceKm,
        string expected)
    {
        Assert.That(AmenityDistanceFormatter.Format(distanceKm), Is.EqualTo(expected));
    }
}
