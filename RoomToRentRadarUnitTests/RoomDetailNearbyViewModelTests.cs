using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.ViewModels;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class RoomDetailNearbyViewModelTests
{
    private static readonly Guid ListingId = Guid.Parse("2f1c1d4c-9b3a-4c49-9f5e-6a0d8f7c1234");

    [Test]
    public async Task Initialize_LoadsGroupsWithVietnameseLabelsAndDistances()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(Payload(
                Group(
                    AmenityCategory.Education,
                    ("THPT Lê Quý Đôn", 850),
                    ("Đại học Bách Khoa", 1250)),
                Group(
                    AmenityCategory.Health,
                    ("Nhà thuốc An Khang", 400))))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Loaded));
            Assert.That(viewModel.IsLoadedVisible, Is.True);
            Assert.That(viewModel.HasGroups, Is.True);
            Assert.That(client.Calls, Has.Count.EqualTo(1));
            Assert.That(client.Calls[0].ListingId, Is.EqualTo(ListingId));
            Assert.That(
                viewModel.Groups.Select(group => group.CategoryLabel),
                Is.EqualTo(new[] { "Giáo dục", "Y tế" }));
            Assert.That(
                viewModel.Groups[0].Items.Select(item => item.DistanceText),
                Is.EqualTo(new[] { "850 m", "1,3 km" }));
            Assert.That(viewModel.Groups[1].Items[0].Name, Is.EqualTo("Nhà thuốc An Khang"));
            Assert.That(viewModel.Attribution, Is.EqualTo("Powered by Google"));
            Assert.That(viewModel.IsStale, Is.False);
            Assert.That(viewModel.IsStaleVisible, Is.False);
        });
    }

    [TestCase(850, "850 m")]
    [TestCase(1000, "1 km")]
    [TestCase(1250, "1,3 km")]
    [TestCase(12345, "12,3 km")]
    public async Task LoadedState_FormatsDistancesInVietnamese(int distanceM, string expected)
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(Payload(Group(AmenityCategory.Shopping, ("Chợ", distanceM))))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.Groups[0].Items[0].DistanceText, Is.EqualTo(expected));
    }

    [Test]
    public async Task Load_WhenStale_PrefixesStaleNoteAndKeepsGroups()
    {
        var payload = new NearbyAmenitiesDto(
            DateTime.UtcNow.AddDays(-31),
            Stale: true,
            Unavailable: false,
            "Powered by Google",
            [Group(AmenityCategory.Transport, ("Bến xe buýt", 300))]);
        var client = new FakeNearbyAmenitiesClient
        {
            Result = new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.Found, payload)
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Loaded));
            Assert.That(viewModel.IsStale, Is.True);
            Assert.That(viewModel.IsStaleVisible, Is.True);
            Assert.That(viewModel.StaleNote, Does.Contain("chưa được cập nhật"));
        });
    }

    [Test]
    public async Task Load_WhenPayloadUnavailable_ShowsUnavailableStateWithoutAttribution()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = new NearbyAmenitiesFetchResult(
                NearbyAmenitiesFetchOutcome.Found,
                new NearbyAmenitiesDto(DateTime.UtcNow, false, true, null, []))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Unavailable));
            Assert.That(viewModel.IsUnavailableVisible, Is.True);
            Assert.That(viewModel.HasGroups, Is.False);
            Assert.That(viewModel.Attribution, Is.Null);
        });
    }

    [Test]
    public async Task Load_WhenListingIsGone_ShowsListingGoneState()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.NotFound, null)
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.ListingGone));
            Assert.That(viewModel.IsListingGoneVisible, Is.True);
            Assert.That(viewModel.IsErrorVisible, Is.False);
        });
    }

    [Test]
    public async Task Load_WhenRateLimited_ShowsRetryMessageWithDelay()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = new NearbyAmenitiesFetchResult(
                NearbyAmenitiesFetchOutcome.RateLimited,
                null,
                TimeSpan.FromSeconds(30))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.RateLimited));
            Assert.That(viewModel.IsRateLimitedVisible, Is.True);
            Assert.That(viewModel.RateLimitedMessage, Does.Contain("30 giây"));
        });
    }

    [Test]
    public async Task Load_WhenRateLimitedWithoutRetryAfter_UsesGenericMessage()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = new NearbyAmenitiesFetchResult(NearbyAmenitiesFetchOutcome.RateLimited, null)
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.RateLimited));
            Assert.That(viewModel.RateLimitedMessage, Does.Contain("ít phút"));
        });
    }

    [Test]
    public async Task Load_WhenApiFails_ShowsErrorAndRetryCommandReloads()
    {
        var client = new FakeNearbyAmenitiesClient { Exception = new HttpRequestException("network down") };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Error));
            Assert.That(viewModel.IsErrorVisible, Is.True);
            Assert.That(viewModel.Groups, Is.Empty);
        });

        client.Exception = null;
        client.Result = FoundResult(Payload(Group(AmenityCategory.Education, ("Trường", 500))));

        await viewModel.RetryCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Loaded));
            Assert.That(viewModel.Groups, Has.Count.EqualTo(1));
            Assert.That(client.Calls, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task Initialize_SameListingAfterLoad_DoesNotRequestAgain()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(Payload(Group(AmenityCategory.Education, ("Trường", 500))))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        viewModel.Initialize(ListingId);
        await Task.Yield();

        Assert.That(client.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Initialize_SameListingAfterError_RetriesTheLoad()
    {
        var client = new FakeNearbyAmenitiesClient { Exception = new HttpRequestException("network down") };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Error));

        client.Exception = null;
        client.Result = FoundResult(Payload(Group(AmenityCategory.Education, ("Trường", 500))));

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Loaded));
        });
    }

    [Test]
    public async Task Initialize_NewListing_ReplacesThePreviousGroups()
    {
        var client = new FakeNearbyAmenitiesClient
        {
            Result = FoundResult(Payload(Group(AmenityCategory.Education, ("Trường", 500))))
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        var otherListingId = Guid.NewGuid();
        viewModel.Initialize(otherListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(client.Calls, Has.Count.EqualTo(2));
            Assert.That(client.Calls[1].ListingId, Is.EqualTo(otherListingId));
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailNearbyState.Loaded));
        });
    }

    [Test]
    public async Task Cancel_StopsTheInFlightRequest()
    {
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeNearbyAmenitiesClient
        {
            Handler = async (_, cancellationToken) =>
            {
                requestStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return FoundResult(Payload());
            }
        };
        var viewModel = CreateViewModel(client);

        viewModel.Initialize(ListingId);
        await requestStarted.Task;

        viewModel.Cancel();

        Assert.That(client.Calls[0].CancellationToken.IsCancellationRequested, Is.True);
    }

    private static RoomDetailNearbyViewModel CreateViewModel(FakeNearbyAmenitiesClient client)
        => new(client);

    private static NearbyAmenitiesFetchResult FoundResult(NearbyAmenitiesDto payload)
        => new(NearbyAmenitiesFetchOutcome.Found, payload);

    private static NearbyAmenitiesDto Payload(params NearbyAmenityGroupDto[] groups)
        => new(DateTime.UtcNow, false, false, "Powered by Google", groups);

    private static NearbyAmenityGroupDto Group(
        AmenityCategory category,
        params (string Name, int DistanceM)[] items)
        => new(
            category,
            1d,
            items
                .Select(item => new NearbyAmenityItemDto(
                    item.Name,
                    category,
                    item.DistanceM,
                    10.7,
                    106.7,
                    null,
                    null))
                .ToList());

    // Initialize starts the load on its own, so the test awaits the auto-started
    // execution instead of invoking the command a second time.
    private static Task AwaitAutoStartedLoadAsync(RoomDetailNearbyViewModel viewModel)
    {
        var executionTask = viewModel.LoadCommand.ExecutionTask;

        Assert.That(executionTask, Is.Not.Null, "Initialize should start the load automatically.");

        return executionTask!;
    }

    private sealed class FakeNearbyAmenitiesClient : INearbyAmenitiesClient
    {
        public Func<Guid, CancellationToken, Task<NearbyAmenitiesFetchResult>>? Handler { get; set; }

        public NearbyAmenitiesFetchResult? Result { get; set; }

        public Exception? Exception { get; set; }

        public List<Call> Calls { get; } = [];

        public Task<NearbyAmenitiesFetchResult> GetForListingAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(new Call(listingId, cancellationToken));

            if (Handler is { } handler)
            {
                return handler(listingId, cancellationToken);
            }

            return Exception is { } exception
                ? Task.FromException<NearbyAmenitiesFetchResult>(exception)
                : Task.FromResult(Result!);
        }

        public Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
            double latitude,
            double longitude,
            double radiusKm,
            IReadOnlyList<RoomToRentRadar.Shared.Nearby.AmenityCategory>? categories = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail view model never queries the area endpoint.");

        public sealed record Call(Guid ListingId, CancellationToken CancellationToken);
    }
}
