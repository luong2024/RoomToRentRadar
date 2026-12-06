using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.Moderation;
using RoomToRentRadar.Api.Services.Notifications;
using RoomToRentRadar.Api.Services.SavedSearches;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

public sealed class PushNotificationWorkerTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static ListingDocument CreateListing(
        string id,
        decimal rent = 2_000_000m,
        bool isVerified = true,
        string status = ListingAvailabilityStatus.Available,
        string moderationStatus = ListingModerationStatus.Approved) => new()
        {
            Id = id,
            CampusId = "ictu-main",
            Title = $"Phòng trọ {id}",
            Status = status,
            IsVerified = isVerified,
            ModerationStatus = moderationStatus,
            Rent = rent,
            Area = 22,
            RoomType = "Studio",
            DistanceMeters = 450,
            Location = new GeoJsonPoint { Coordinates = [105.8066, 21.5850] },
            Landlord = new LandlordDocument { Id = "landlord-01", Name = "Chủ trọ", Phone = "0988000111" }
        };

    private static SavedSearchDocument CreateSavedSearch(string id = "search-1", string userId = "student-01") => new()
    {
        Id = id,
        UserId = userId,
        Name = "Phòng gần ICTU <= 2.5tr",
        CampusId = "ictu-main",
        MaxRent = 2_500_000m,
        AlertsEnabled = true,
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task ProcessListingAsync_DispatchesPush_WhenVerifiedListingMatchesSavedSearch()
    {
        var listing = CreateListing("room-2026-n1", rent: 1_900_000m);
        var listingRepo = new InMemoryListingRepository([listing]);
        var searchRepo = new InMemorySavedSearchRepository();
        await searchRepo.UpsertAsync(CreateSavedSearch());

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
        var alertRules = new SavedSearchAlertRules(searchRepo, listingRepo, clock);
        var sender = new InMemoryPushNotificationSender(NullLogger<InMemoryPushNotificationSender>.Instance);
        var store = new InMemoryPushNotificationStore();
        var processor = new VerifiedListingNotificationProcessor(
            alertRules,
            sender,
            store,
            clock,
            NullLogger<VerifiedListingNotificationProcessor>.Instance);

        var count = await processor.ProcessListingAsync(listing.Id);

        count.Should().Be(1);
        sender.Dispatched.Should().ContainSingle(n => n.UserId == "student-01" && n.ListingId == listing.Id);
        var stored = await store.GetByUserAsync("student-01");
        stored.Should().ContainSingle(n => n.ListingId == listing.Id);
    }

    [Fact]
    public async Task ProcessListingAsync_EnforcesDailyLimitOfThreeAlertsAndPreventsDuplicates()
    {
        var listings = Enumerable.Range(1, 4)
            .Select(i => CreateListing($"room-2026-cap-{i}", rent: 2_000_000m))
            .ToArray();
        var listingRepo = new InMemoryListingRepository(listings);
        var searchRepo = new InMemorySavedSearchRepository();
        await searchRepo.UpsertAsync(CreateSavedSearch());

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var alertRules = new SavedSearchAlertRules(searchRepo, listingRepo, clock);
        var sender = new InMemoryPushNotificationSender(NullLogger<InMemoryPushNotificationSender>.Instance);
        var store = new InMemoryPushNotificationStore();
        var processor = new VerifiedListingNotificationProcessor(
            alertRules,
            sender,
            store,
            clock,
            NullLogger<VerifiedListingNotificationProcessor>.Instance);

        (await processor.ProcessListingAsync("room-2026-cap-1")).Should().Be(1);
        (await processor.ProcessListingAsync("room-2026-cap-1")).Should().Be(0); // trùng listing
        (await processor.ProcessListingAsync("room-2026-cap-2")).Should().Be(1);
        (await processor.ProcessListingAsync("room-2026-cap-3")).Should().Be(1);
        (await processor.ProcessListingAsync("room-2026-cap-4")).Should().Be(0); // vượt ngưỡng 3/ngày

        sender.Dispatched.Should().HaveCount(3);
    }

    [Fact]
    public async Task ModerationApprove_EnqueuesListing_AndBackgroundWorkerDispatchesPush()
    {
        var pending = CreateListing(
            "room-2026-mod-push",
            rent: 2_100_000m,
            isVerified: false,
            status: ListingAvailabilityStatus.PendingReview,
            moderationStatus: ListingModerationStatus.PendingReview);

        var listingRepo = new InMemoryListingRepository([pending]);
        var searchRepo = new InMemorySavedSearchRepository();
        await searchRepo.UpsertAsync(CreateSavedSearch());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)));
        services.AddSingleton<IListingRepository>(listingRepo);
        services.AddSingleton<ISavedSearchRepository>(searchRepo);
        services.AddSingleton<IModerationAuditRepository, InMemoryModerationAuditRepository>();
        services.AddSingleton<IVerifiedListingAlertQueue, InMemoryVerifiedListingAlertQueue>();
        services.AddSingleton<IPushNotificationSender, InMemoryPushNotificationSender>();
        services.AddSingleton<IPushNotificationStore, InMemoryPushNotificationStore>();
        services.AddScoped<ISavedSearchAlertRules, SavedSearchAlertRules>();
        services.AddScoped<IVerifiedListingNotificationProcessor, VerifiedListingNotificationProcessor>();
        services.AddScoped<IListingModerationService, ListingModerationService>();

        await using var provider = services.BuildServiceProvider();
        var worker = new VerifiedListingNotificationWorker(
            provider.GetRequiredService<IVerifiedListingAlertQueue>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<VerifiedListingNotificationWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            await using (var scope = provider.CreateAsyncScope())
            {
                var moderationService = scope.ServiceProvider.GetRequiredService<IListingModerationService>();
                await moderationService.ModerateListingAsync(
                    pending.Id,
                    "mod-01",
                    new ModerationDecisionRequest { Decision = "Approve", Note = "Đạt chuẩn" });
            }

            var store = provider.GetRequiredService<IPushNotificationStore>();
            IReadOnlyList<PushNotificationDto> delivered = [];
            for (var attempt = 0; attempt < 25; attempt++)
            {
                delivered = await store.GetByUserAsync("student-01");
                if (delivered.Count > 0)
                {
                    break;
                }

                await Task.Delay(40);
            }

            delivered.Should().ContainSingle(n => n.ListingId == pending.Id);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task NotificationsController_GetMine_EnforcesIdentityAndReturnsUserNotifications()
    {
        var store = new InMemoryPushNotificationStore();
        await store.RecordSentAsync(new PushNotificationDto
        {
            NotificationId = "n-1",
            UserId = "student-01",
            ListingId = "room-2026-n1",
            Title = "Phòng mới",
            SentAt = DateTimeOffset.UtcNow
        });

        var controller = new NotificationsController(store)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var unauthorized = await controller.GetMine();
        (unauthorized.Result as ObjectResult)?.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        controller.HttpContext.Request.Headers["X-User-Id"] = "student-01";
        var ok = (await controller.GetMine()).Result.Should().BeOfType<OkObjectResult>().Subject;
        var items = ok.Value.Should().BeAssignableTo<IReadOnlyList<PushNotificationDto>>().Subject;
        items.Should().ContainSingle(n => n.NotificationId == "n-1");
    }
}
