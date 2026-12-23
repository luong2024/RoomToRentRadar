namespace RoomToRentRadar.Adapters.Tests.Inbound;

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Application.Ports.Inbound;

[TestFixture]
public sealed class LandlordListingsControllerTests
{
    [Test]
    public async Task Create_AuthenticatedLandlord_UsesIdentityAndPreservesExistingFormContract()
    {
        var ownerId = Guid.NewGuid();
        var create = new CaptureCreateUseCase();
        var controller = CreateController(create, ownerId);
        var form = new ListingFormRequest
        {
            Title = "Listing title",
            Address = "10 Main Street",
            MonthlyRentVnd = 2500000,
            DepositVnd = 0,
            AreaM2 = 22,
            RoomType = "BoardingRoom"
        };

        var result = await controller.Create(form, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.TypeOf<CreatedResult>());
            Assert.That(create.OwnerId, Is.EqualTo(ownerId));
            Assert.That(create.Request!.Title, Is.EqualTo("Listing title"));
            Assert.That(create.Request.DepositVnd, Is.Zero);
            Assert.That(create.Request.RoomType, Is.EqualTo("BoardingRoom"));
        });
    }

    [Test]
    public async Task Create_MissingTrustedIdentity_ReturnsUnauthorizedWithoutCallingUseCase()
    {
        var create = new CaptureCreateUseCase();
        var controller = CreateController(create, null);

        var result = await controller.Create(new ListingFormRequest(), CancellationToken.None);

        Assert.That(result, Is.TypeOf<UnauthorizedResult>());
        Assert.That(create.WasCalled, Is.False);
    }

    [Test]
    public void Controller_RequiresLandlordOnlyPolicy()
    {
        var authorization = typeof(LandlordListingsController).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>().Single();

        Assert.That(authorization.Policy, Is.EqualTo(AuthorizationPolicies.LandlordOnly));
    }

    [Test]
    public void Constructor_NullRequiredDependencies_ThrowsArgumentNullException()
    {
        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => new LandlordListingsController(
                new CaptureCreateUseCase(),
                new NoOpUpdateUseCase(),
                new NoOpUnpublishUseCase(),
                new NoOpGetListingCoordinatesUseCase(),
                null!,
                new NoOpGetLandlordListingDetailUseCase()));

            Assert.Throws<ArgumentNullException>(() => new LandlordListingsController(
                new CaptureCreateUseCase(),
                new NoOpUpdateUseCase(),
                new NoOpUnpublishUseCase(),
                new NoOpGetListingCoordinatesUseCase(),
                new NoOpGetLandlordListingsUseCase(),
                null!));
        });
    }

    [Test]
    public void Update_WithReplaceGalleryAndPanoramaUrlsToRetain_ThrowsRequestValidationException()
    {
        var controller = CreateController(new CaptureCreateUseCase(), Guid.NewGuid());
        var request = new ListingFormRequest
        {
            ReplaceGallery = true,
            PanoramaUrlsToRetain = ["https://cdn.example.com/pano-1.jpg"]
        };

        var ex = Assert.ThrowsAsync<RoomToRentRadar.Application.Exceptions.RequestValidationException>(
            () => controller.Update("listing-1", request, CancellationToken.None));

        Assert.That(ex!.Errors.ContainsKey("panoramaUrlsToRetain"), Is.True);
    }

    private static LandlordListingsController CreateController(CaptureCreateUseCase create, Guid? ownerId)
    {
        var controller = new LandlordListingsController(
            create,
            new NoOpUpdateUseCase(),
            new NoOpUnpublishUseCase(),
            new NoOpGetListingCoordinatesUseCase(),
            new NoOpGetLandlordListingsUseCase(),
            new NoOpGetLandlordListingDetailUseCase());
        var claims = ownerId.HasValue ? new[] { new Claim(ClaimTypes.NameIdentifier, ownerId.Value.ToString("D")) } : [];
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
        };
        return controller;
    }

    private sealed class CaptureCreateUseCase : ICreateListingUseCase
    {
        public Guid OwnerId { get; private set; }
        public ListingWriteRequest? Request { get; private set; }
        public bool WasCalled => Request is not null;

        public Task<ListingWriteResult> ExecuteAsync(Guid ownerId, ListingWriteRequest request, CancellationToken cancellationToken = default)
        {
            OwnerId = ownerId;
            Request = request;
            return Task.FromResult(new ListingWriteResult("listing-id", "Pending", []));
        }
    }

    private sealed class NoOpGetListingCoordinatesUseCase : IGetListingCoordinatesUseCase
    {
        public Task<ListingCoordinatesResult> ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ListingCoordinatesResult(listingId, null));
    }

    private sealed class NoOpUpdateUseCase : IUpdateListingUseCase
    {
        public Task<ListingWriteResult> ExecuteAsync(Guid ownerId, string listingId, ListingWriteRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ListingWriteResult(listingId, "Pending", []));
    }

    private sealed class NoOpUnpublishUseCase : IUnpublishListingUseCase
    {
        public Task ExecuteAsync(Guid ownerId, string listingId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpGetLandlordListingsUseCase : IGetLandlordListingsUseCase
    {
        public Task<IReadOnlyList<LandlordListingSummary>> ExecuteAsync(Guid landlordId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LandlordListingSummary>>([]);
    }

    private sealed class NoOpGetLandlordListingDetailUseCase : IGetLandlordListingDetailUseCase
    {
        public Task<LandlordListingDetail> ExecuteAsync(Guid landlordId, string listingId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
