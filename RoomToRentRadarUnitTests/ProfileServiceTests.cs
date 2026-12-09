using RoomToRentRadar.Models.Profile;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using Moq;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ProfileServiceTests
{
    [Test]
    public async Task UpdateAsync_WhenSessionChangesDuringFrontUrlRequest_DoesNotRequestBackOrUpload()
    {
        var user = new AuthUser(Guid.NewGuid(), "a@example.com", "LANDLORD", "LOCAL", true);
        var next = new AuthUser(Guid.NewGuid(), "b@example.com", "LANDLORD", "LOCAL", true);
        var session = new Mock<IAuthenticationSessionService>();
        var currentUser = user;
        long epoch = 1;
        session.SetupGet(x => x.IsAuthenticated).Returns(true);
        session.SetupGet(x => x.CurrentUser).Returns(() => currentUser);
        session.SetupGet(x => x.SessionEpoch).Returns(() => epoch);
        var client = new FakeApiClient();
        var pending = new TaskCompletionSource<KycUploadUrlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.PendingUpload = pending.Task;
        var handler = new RecordingUploadHandler();
        using var http = new HttpClient(handler);
        var service = new ProfileService(client, http, session.Object);
        var profile = new ProfileApiDto { UserId = user.Id, Role = "LANDLORD", FullName = "A", Landlord = new()
        {
            CitizenIdNumber = "001202009999", CitizenIdIssueDate = new DateOnly(2021, 6, 15),
            IdentityFrontDocument = new([1], "image/jpeg"), IdentityBackDocument = new([2], "image/png")
        }};

        var saving = service.UpdateAsync(profile, null);
        currentUser = next;
        epoch++;
        session.Raise(x => x.CurrentUserChanged += null, session.Object, next);
        pending.SetResult(new KycUploadUrlResponse("front", "https://storage.example/front", DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.ThrowsAsync<OperationCanceledException>(async () => await saving);
        Assert.Multiple(() =>
        {
            Assert.That(client.PostRequests, Has.Count.EqualTo(1));
            Assert.That(handler.Uploads, Is.Empty);
            Assert.That(client.PutRequest, Is.Null);
        });
    }

    [Test]
    public async Task UpdateAsync_WhenStudent_UsesTenantEndpointAndSelectedAvatar()
    {
        var client = new FakeApiClient();
        var service = new ProfileService(client);
        var profile = new ProfileApiDto
        {
            Role = "STUDENT",
            FullName = "Student",
            Tenant = new TenantProfileDto { University = "ICTU" }
        };

        await service.UpdateAsync(profile, "data:image/jpeg;base64,avatar-data");

        Assert.Multiple(() =>
        {
            Assert.That(client.PutEndpoint, Is.EqualTo("api/v1/profiles/me/tenant"));
            Assert.That(((UpdateTenantProfileRequest)client.PutRequest!).AvatarUrl, Is.EqualTo("data:image/jpeg;base64,avatar-data"));
        });
    }

    [TestCase("LANDLORD", "api/v1/profiles/me/landlord")]
    [TestCase("ADMIN", "api/v1/profiles/me/admin")]
    public async Task UpdateAsync_WhenRoleRequiresSpecificEndpoint_UsesMatchingEndpoint(string role, string expectedEndpoint)
    {
        var client = new FakeApiClient();
        var service = new ProfileService(client);
        var profile = new ProfileApiDto
        {
            Role = role,
            FullName = "Profile user",
            Landlord = new LandlordProfileDto(),
            Admin = new AdminProfileDto()
        };

        await service.UpdateAsync(profile, null);

        Assert.That(client.PutEndpoint, Is.EqualTo(expectedEndpoint));
    }

    [Test]
    public async Task UpdateAsync_WhenLandlordSubmitsCompleteKyc_UploadsBothDocumentsAndSendsTheirBlobNames()
    {
        var client = new FakeApiClient();
        client.KycUploads.Enqueue(new KycUploadUrlResponse("staging/user/front.jpg", "https://storage.example/front", DateTimeOffset.UtcNow.AddMinutes(5)));
        client.KycUploads.Enqueue(new KycUploadUrlResponse("staging/user/back.png", "https://storage.example/back", DateTimeOffset.UtcNow.AddMinutes(5)));
        var uploadHandler = new RecordingUploadHandler();
        using var uploadClient = new HttpClient(uploadHandler);
        var service = new ProfileService(client, uploadClient);
        var profile = new ProfileApiDto
        {
            Role = "LANDLORD",
            FullName = "Landlord",
            Landlord = new LandlordProfileDto
            {
                CitizenIdNumber = "001202009999",
                CitizenIdIssueDate = new DateOnly(2021, 6, 15),
                IdentityFrontDocument = new KycDocumentInput([1, 2, 3], "image/jpeg"),
                IdentityBackDocument = new KycDocumentInput([4, 5, 6], "image/png")
            }
        };

        await service.UpdateAsync(profile, null);

        var request = (UpdateLandlordProfileRequest)client.PutRequest!;
        Assert.Multiple(() =>
        {
            Assert.That(client.PostRequests.Select(request => ((CreateKycUploadUrlRequest)request).DocumentSide),
                Is.EquivalentTo(["front", "back"]));
            Assert.That(uploadHandler.Uploads.Select(upload => upload.Url), Is.EquivalentTo(["https://storage.example/front", "https://storage.example/back"]));
            Assert.That(uploadHandler.Uploads.Select(upload => upload.BlobType), Is.All.EqualTo("BlockBlob"));
            Assert.That(request.CitizenIdNumber, Is.EqualTo("001202009999"));
            Assert.That(request.CitizenIdIssueDate, Is.EqualTo(new DateOnly(2021, 6, 15)));
            Assert.That(request.IdentityFrontBlobName, Is.EqualTo("staging/user/front.jpg"));
            Assert.That(request.IdentityBackBlobName, Is.EqualTo("staging/user/back.png"));
        });
    }

    [Test]
    public void UpdateAsync_WhenLandlordKycIsIncomplete_DoesNotRequestUploadUrlsOrSaveProfile()
    {
        var client = new FakeApiClient();
        var service = new ProfileService(client);
        var profile = new ProfileApiDto
        {
            Role = "LANDLORD",
            FullName = "Landlord",
            Landlord = new LandlordProfileDto
            {
                CitizenIdNumber = "001202009999",
                IdentityFrontDocument = new KycDocumentInput([1, 2, 3], "image/jpeg")
            }
        };

        var exception = Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(profile, null));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Does.Contain("both sides"));
            Assert.That(client.PostRequests, Is.Empty);
            Assert.That(client.PutRequest, Is.Null);
        });
    }

    private sealed class FakeApiClient : IApiClient
    {
        public string? PutEndpoint { get; private set; }
        public object? PutRequest { get; private set; }
        public List<object> PostRequests { get; } = [];
        public Queue<KycUploadUrlResponse> KycUploads { get; } = new();
        public Task<KycUploadUrlResponse>? PendingUpload { get; set; }

        public Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default) =>
            Task.FromResult<TResponse?>(default);

        public Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
        {
            PutEndpoint = endpoint;
            PutRequest = request;
            return Task.FromResult<TResponse?>(default);
        }

        public async Task<TResponse?> PostAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
        {
            PostRequests.Add(request!);
            Assert.That(endpoint, Is.EqualTo("api/v1/profiles/me/landlord/kyc-upload-url"));
            var result = PendingUpload is null ? KycUploads.Dequeue() : await PendingUpload;
            return (TResponse?)(object)result;
        }
    }

    private sealed class RecordingUploadHandler : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Url, string? BlobType)> Uploads { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uploads.Enqueue((request.RequestUri!.ToString(), request.Headers.GetValues("x-ms-blob-type").SingleOrDefault()));
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
            Assert.That(request.Content, Is.Not.Null);
            await request.Content!.LoadIntoBufferAsync(cancellationToken);
            return new HttpResponseMessage(System.Net.HttpStatusCode.Created);
        }
    }
}
