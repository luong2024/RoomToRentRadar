using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Routing;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Outbound.Storage;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.RentalConfirmations;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public sealed class RentalConfirmationIntegrationTests
{
    private const string Route = "/api/v1/rental-confirmation-requests";
    private const int RentalWritePermitLimit = 8;
    private static readonly byte[] Png = KycDocumentStorageService.CreateMinimalImage("image/png");
    private AuthWebApplicationFactory _factory = null!;
    private WebApplicationFactory<Program> _host = null!;
    private HttpClient _client = null!;
    private TestContractStorage _storage = null!;
    private Guid _owner;
    private Guid _reviewer;
    private readonly Dictionary<Guid, string> _tokens = new();

    [SetUp]
    public async Task SetUp()
    {
        _storage = new TestContractStorage();
        _tokens.Clear();
        _factory = new AuthWebApplicationFactory();
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "room-a", Title = "Room A", Address = "10 Shared Street", IsVerified = true
        });
        _factory.RoomRepository.Upsert(new Room
        {
            Id = "room-b", Title = "Room B", Address = "10 Shared Street", IsVerified = true,
            Status = RoomStatus.Rented
        });
        _host = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["RateLimiting:RentalConfirmationPermitLimit"] = RentalWritePermitLimit.ToString(),
                    ["RateLimiting:RentalConfirmationWindowSeconds"] = "300",
                    ["RentalConfirmationRouting:Rooms:room-b:PropertyId"] = "property-a",
                    ["RentalConfirmationRouting:Rooms:room-b:BuildingId"] = "east",
                    ["RentalConfirmationRouting:Rooms:room-b:UnitLabel"] = "E-204",
                    ["RentalConfirmationRouting:Properties:property-a:Buildings:east:Authorized"] = "true"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IRentalContractStorage>();
                services.AddSingleton<IRentalContractStorage>(_storage);
            });
        });
        _client = _host.CreateClient();
        _owner = await CreateUserAsync(UserRole.Student);
        _reviewer = await CreateUserAsync(UserRole.Landlord);
        Routing.Properties["property-a"].Buildings["east"].LandlordUserId = _reviewer;
    }

    private RentalConfirmationRoutingOptions Routing =>
        _host.Services.GetRequiredService<IOptionsMonitor<RentalConfirmationRoutingOptions>>().CurrentValue;

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _host.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ResolveSubmission_UsesExactKeyAndOwnerAndFencesClosedKeys()
    {
        var key = Guid.NewGuid();
        var saved = await CreateAsync(_owner, key);
        var other = await CreateUserAsync(UserRole.Student);
        using var otherReceipt = await GetAsync(other, $"{Route}/submissions/{key:D}");
        Assert.That(otherReceipt.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var receipt = await GetAsync(_owner, $"{Route}/submissions/{key:D}");
        Assert.That(receipt.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await receipt.Content.ReadFromJsonAsync<RentalConfirmationResponse>())?.RequestId,
            Is.EqualTo(saved.RequestId));

        using var closeSaved = Authorized(HttpMethod.Post, $"{Route}/submissions/{key:D}/close", _owner);
        using var committed = await _client.SendAsync(closeSaved);
        Assert.That(committed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await committed.Content.ReadFromJsonAsync<RentalConfirmationResponse>())?.RequestId,
            Is.EqualTo(saved.RequestId));
        var missingKey = Guid.NewGuid();
        using var closeMissing = Authorized(HttpMethod.Post, $"{Route}/submissions/{missingKey:D}/close", _owner);
        using var closed = await _client.SendAsync(closeMissing);
        Assert.That(closed.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var delayed = await SendAsync(_owner, missingKey);
        Assert.That(delayed.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var problem = await delayed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(problem.GetProperty("code").GetString(), Is.EqualTo("submission_closed"));
        Assert.That((await ListAsync(_owner)).Items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task RentalWriteRateLimit_IsSharedByPostActionsAndIsolatedByAccount()
    {
        var key = Guid.NewGuid();
        var created = await CreateAsync(_owner, key);
        var detailPath = $"{Route}/{created.RequestId}";
        var resubmitPath = $"/{created.RequestId}/resubmit";
        await MarkNeedsInformationAsync(created.RequestId);

        for (var used = 1; used < RentalWritePermitLimit - 1; used++)
        {
            using var replay = await SendAsync(_owner, key);
            Assert.That(replay.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        using var lastPermit = await SendAsync(_owner, Guid.NewGuid(), resubmitPath, version: 1, omitFile: true);
        Assert.That(lastPermit.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var limitedSubmit = await SendAsync(_owner, Guid.NewGuid(), mediaType: "text/plain");
        Assert.That(limitedSubmit.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        var problem = await limitedSubmit.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(problem.GetProperty("status").GetInt32(), Is.EqualTo(429));

        using var limitedResubmit = await SendAsync(_owner, Guid.NewGuid(), resubmitPath, version: 2, omitFile: true);
        Assert.That(limitedResubmit.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(_storage.Documents, Has.Count.EqualTo(1));
        Assert.That((await ListAsync(_owner)).Items, Has.Count.EqualTo(1));
        using var detail = await GetAsync(_owner, detailPath);
        using var download = await GetAsync(_owner, $"{detailPath}/contract");
        Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var other = await CreateUserAsync(UserRole.Student);
        await CreateAsync(other, Guid.NewGuid());
    }

    [Test]
    public async Task Routes_EnforceRoleAndOwnershipIncludingContractDownload()
    {
        using var anonymous = await _client.GetAsync(Route);
        using var landlordRequest = Authorized(HttpMethod.Get, Route, await CreateUserAsync(UserRole.Landlord));
        using var landlord = await _client.SendAsync(landlordRequest);
        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(landlord.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        var created = await CreateAsync(_owner, Guid.NewGuid());
        var other = await CreateUserAsync(UserRole.Student);
        foreach (var suffix in new[] { "", "/contract" })
        {
            using var denied = await GetAsync(other, $"{Route}/{created.RequestId}{suffix}");
            Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }
        using var deniedResubmit = await SendAsync(other, Guid.NewGuid(), $"/{created.RequestId}/resubmit", version: 1);
        Assert.That(deniedResubmit.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var document = await GetAsync(_owner, $"{Route}/{created.RequestId}/contract");
        Assert.That(document.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(document.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(document.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
        Assert.That(await document.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));
    }

    [Test]
    public async Task History_DistinguishesRoomsAtSameAddressAndTenantsInSameRoom()
    {
        var other = await CreateUserAsync(UserRole.Student);
        var sharedKey = Guid.NewGuid();
        var first = await CreateAsync(_owner, sharedKey);
        var second = await CreateAsync(other, sharedKey);
        var rentedRoom = await CreateAsync(_owner, Guid.NewGuid(), "room-b");
        Assert.That(first.RequestId, Is.Not.EqualTo(second.RequestId));
        Assert.That(first.Room.RoomId, Is.EqualTo("room-a"));
        Assert.That(rentedRoom.Room.RoomId, Is.EqualTo("room-b"));

        var page = await ListAsync(_owner, "?limit=1");
        Assert.That(page.Items, Has.Count.EqualTo(1));
        Assert.That(page.NextCursor, Is.Not.Null);
        var next = await ListAsync(_owner, $"?limit=1&cursor={Uri.EscapeDataString(page.NextCursor!)}");
        Assert.That(next.Items.Select(item => item.RequestId).Concat(page.Items.Select(item => item.RequestId)),
            Is.EquivalentTo(new[] { first.RequestId, rentedRoom.RequestId }));
        Assert.That((await ListAsync(other)).Items.Select(item => item.RequestId), Is.EqualTo(new[] { second.RequestId }));
    }

    [Test]
    public async Task InvalidSubmissions_ReturnFieldErrorsWithoutWritingContracts()
    {
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), date: "9999-01-01"),
            HttpStatusCode.BadRequest, "moveInDate", "future_date");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), roomId: "missing"),
            HttpStatusCode.BadRequest, "roomId", "room_not_found");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), omitFile: true),
            HttpStatusCode.BadRequest, "contract", "required");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), mediaType: "text/plain"),
            HttpStatusCode.BadRequest, "contract", "unsupported_file_type");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), mediaType: "image/jpeg"),
            HttpStatusCode.BadRequest, "contract", "unreadable_file");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), bytes: "%PDF-1.7\n%%EOF"u8.ToArray(), mediaType: "application/pdf"),
            HttpStatusCode.BadRequest, "contract", "unreadable_file");
        await AssertError(await SendAsync(_owner, Guid.NewGuid(), bytes: new byte[5 * 1024 * 1024 + 1]),
            HttpStatusCode.RequestEntityTooLarge, "contract", "file_too_large");
        Assert.That(_storage.Documents, Is.Empty);
        Assert.That((await ListAsync(_owner)).Items, Is.Empty);
    }

    [Test]
    public async Task PdfContract_CanBeDownloadedByOwnerWithoutExposingBlobAddress()
    {
        var pdf = new PdfDocumentBuilder();
        pdf.AddPage(PageSize.A4);
        pdf.AddPage(PageSize.A4);
        var bytes = pdf.Build();
        using var response = await SendAsync(_owner, Guid.NewGuid(), bytes: bytes, mediaType: "application/pdf");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Not.Contain("blobKey").And.Not.Contain("private-contract"));
        var record = JsonSerializer.Deserialize<RentalConfirmationResponse>(body, JsonSerializerOptions.Web)!;
        using var download = await GetAsync(_owner, $"{Route}/{record.RequestId}/contract");
        Assert.That(download.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(bytes));
    }

    [Test]
    public async Task RetryAndConcurrentSubmit_WithOneKey_CreateOneRequest()
    {
        var key = Guid.NewGuid();
        _storage.PauseUploads = true;
        var firstSubmit = SendAsync(_owner, key);
        await _storage.UploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
        try
        {
            using var concurrent = await SendAsync(_owner, key);
            Assert.That(concurrent.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(concurrent.Headers.RetryAfter, Is.Not.Null);
        }
        finally
        {
            _storage.ResumeUpload.TrySetResult();
        }
        using var first = await firstSubmit;
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var initial = await first.Content.ReadFromJsonAsync<RentalConfirmationResponse>();
        var retry = await CreateAsync(_owner, key);
        Assert.That(retry.RequestId, Is.EqualTo(initial!.RequestId));
        using var different = await SendAsync(_owner, key, roomId: "room-b");
        Assert.That(different.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(_storage.Documents, Has.Count.EqualTo(1));
        Assert.That((await ListAsync(_owner)).Items, Has.Count.EqualTo(1));

    }

    [Test]
    public async Task FailedUpload_LeavesHistoryEmptyAndAllowsRetryWithoutLeakingDetails()
    {
        var key = Guid.NewGuid();
        _storage.FailUpload = true;
        using var failure = await SendAsync(_owner, key);
        Assert.That(failure.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(await failure.Content.ReadAsStringAsync(), Does.Not.Contain("blobKey"));
        Assert.That((await ListAsync(_owner)).Items, Is.Empty);
        _storage.FailUpload = false;
        using var mismatch = await SendAsync(_owner, key, roomId: "room-b");
        Assert.That(mismatch.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var problem = await mismatch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(problem.GetProperty("code").GetString(), Is.EqualTo("idempotency_key_reused"));
        await CreateAsync(_owner, key);
        Assert.That((await ListAsync(_owner)).Items, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Resubmit_RequiresNeedsMoreInformationAndPreservesContractOnFailedReplacement()
    {
        var initial = await CreateAsync(_owner, Guid.NewGuid());
        var suffix = $"/{initial.RequestId}/resubmit";
        using var rejected = await SendAsync(_owner, Guid.NewGuid(), suffix, version: 1);
        Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        await MarkNeedsInformationAsync(initial.RequestId);

        var key = Guid.NewGuid();
        var replacement = KycDocumentStorageService.CreateMinimalImage("image/jpeg");
        _storage.FailUpload = true;
        using var failed = await SendAsync(_owner, key, suffix, version: 1, roomId: "room-b",
            bytes: replacement, mediaType: "image/jpeg");
        Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        using var preserved = await GetAsync(_owner, $"{Route}/{initial.RequestId}/contract");
        Assert.That(await preserved.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));

        _storage.FailUpload = false;
        using var mismatch = await SendAsync(_owner, key, suffix, version: 1);
        Assert.That(mismatch.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var problem = await mismatch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.That(problem.GetProperty("code").GetString(), Is.EqualTo("idempotency_key_reused"));
        using var success = await SendAsync(_owner, key, suffix, version: 1, roomId: "room-b",
            bytes: replacement, mediaType: "image/jpeg");
        Assert.That(success.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updated = (await success.Content.ReadFromJsonAsync<RentalConfirmationResponse>())!;
        Assert.That(updated.RequestId, Is.EqualTo(initial.RequestId));
        Assert.That(updated.SubmissionVersion, Is.EqualTo(2));
        Assert.That(updated.Room.RoomId, Is.EqualTo("room-b"));
        Assert.That(updated.Status, Is.EqualTo(RentalConfirmationRequest.PendingConfirmation));
        using var replay = await SendAsync(_owner, key, suffix, version: 1, roomId: "room-b",
            bytes: replacement, mediaType: "image/jpeg");
        Assert.That(replay.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var stale = await SendAsync(_owner, Guid.NewGuid(), suffix, version: 1, omitFile: true);
        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var current = await GetAsync(_owner, $"{Route}/{initial.RequestId}/contract");
        Assert.That(await current.Content.ReadAsByteArrayAsync(), Is.EqualTo(replacement));
    }

    [Test]
    public async Task Resubmit_WithConcurrentReplacementsCommitsOnlyOneAndCanLaterKeepItsContract()
    {
        var initial = await CreateAsync(_owner, Guid.NewGuid());
        await MarkNeedsInformationAsync(initial.RequestId);
        var suffix = $"/{initial.RequestId}/resubmit";
        _storage.PauseUploads = true;
        var firstSubmit = SendAsync(_owner, Guid.NewGuid(), suffix, version: 1);
        var secondSubmit = SendAsync(_owner, Guid.NewGuid(), suffix, version: 1);
        try
        {
            await _storage.SecondPausedUploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            _storage.ResumeUpload.TrySetResult();
        }
        using var first = await firstSubmit;
        using var second = await secondSubmit;
        Assert.That(new[] { first.StatusCode, second.StatusCode },
            Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.That((await ListAsync(_owner)).Items.Single().SubmissionVersion, Is.EqualTo(2));

        await MarkNeedsInformationAsync(initial.RequestId);
        var writes = _storage.Documents.Count;
        using var update = await SendAsync(_owner, Guid.NewGuid(), suffix, version: 2, date: "2020-01-02", omitFile: true);
        Assert.That(update.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var versionThree = (await update.Content.ReadFromJsonAsync<RentalConfirmationResponse>())!;
        Assert.That(versionThree.MoveInDate, Is.EqualTo(new DateOnly(2020, 1, 2)));
        Assert.That(versionThree.SubmissionVersion, Is.EqualTo(3));
        Assert.That(_storage.Documents, Has.Count.EqualTo(writes));
        using var contract = await GetAsync(_owner, $"{Route}/{initial.RequestId}/contract");
        Assert.That(await contract.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));
    }

    [Test]
    public async Task AppReview_SeparatesRecipientsAndVersionsAcrossSubmissionAndDecisions()
    {
        const string reviews = "/api/v1/landlord/rental-confirmation-requests";
        const string inbox = "/api/v1/notifications";
        var otherReviewer = await CreateUserAsync(UserRole.Landlord);
        var admin = await CreateUserAsync(UserRole.Admin);
        var key = Guid.NewGuid();
        var initial = await CreateAsync(_owner, key, "room-b");
        await CreateAsync(_owner, key, "room-b");
        var unrelated = await CreateAsync(_owner, Guid.NewGuid(), "room-a");

        async Task<RentalWorkspacePage<RentalInboxItem>> Inbox(Guid user)
        {
            using var response = await GetAsync(user, inbox);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<RentalWorkspacePage<RentalInboxItem>>())!;
        }

        async Task<HttpResponseMessage> Decide(Guid user, int version, string decision, string? reason = null)
        {
            using var request = Authorized(HttpMethod.Post, $"{reviews}/{initial.RequestId}/decision", user);
            request.Content = JsonContent.Create(new RentalDecisionInput(version, decision, reason));
            return await _client.SendAsync(request);
        }

        Assert.That((await Inbox(_reviewer)).Items.Select(item => item.RequestId), Is.EqualTo(new[] { initial.RequestId }));
        Assert.That((await Inbox(otherReviewer)).Items, Is.Empty);
        Assert.That((await Inbox(_owner)).Items, Is.Empty);
        using var pending = await GetAsync(_reviewer, reviews);
        var pendingPage = await pending.Content.ReadFromJsonAsync<RentalWorkspacePage<RentalReviewResponse>>();
        Assert.That(pendingPage?.Items.Select(item => item.RequestId), Is.EqualTo(new[] { initial.RequestId }));
        using var wrong = await Decide(otherReviewer, 1, "confirm");
        using var technical = await Decide(admin, 1, "confirm");
        using var noReason = await Decide(_reviewer, 1, "reject");
        var agreement = $"{reviews}/{initial.RequestId}/contract?expectedSubmissionVersion=";
        using var contract = await GetAsync(_reviewer, agreement + "1");
        Assert.That(contract.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(contract.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
        Assert.That(contract.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(await contract.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));
        using var foreignContract = await GetAsync(otherReviewer, agreement + "1");
        using var studentContract = await GetAsync(_owner, agreement + "1");
        Assert.That(foreignContract.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(studentContract.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(technical.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(noReason.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var registration = Routing.Properties["property-a"].Buildings["east"];
        registration.Authorized = false;
        Assert.That((await Inbox(_reviewer)).Items, Is.Empty);
        using var revoked = await Decide(_reviewer, 1, "confirm");
        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        registration.Authorized = true;

        using var info = await Decide(_reviewer, 1, "requestMoreInformation", "Check move-in date");
        using var closedContract = await GetAsync(_reviewer, agreement + "1");
        Assert.That(closedContract.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var retry = await Decide(_reviewer, 1, "requestMoreInformation", "Check move-in date");
        Assert.That(info.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var notice = (await Inbox(_owner)).Items.Single();
        using var forbiddenRead = Authorized(HttpMethod.Put, $"{inbox}/{notice.Id}/read", otherReviewer);
        using var ignored = await _client.SendAsync(forbiddenRead);
        Assert.That(ignored.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        using var read = Authorized(HttpMethod.Put, $"{inbox}/{notice.Id}/read", _owner);
        using var marked = await _client.SendAsync(read);
        Assert.That(marked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await Inbox(_owner)).Items.Single().ReadAt, Is.Not.Null);
        using var count = await GetAsync(_owner, $"{inbox}/unread-count");
        Assert.That((await count.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("count").GetInt32(), Is.Zero);

        using var detail = await GetAsync(_owner, $"{Route}/{initial.RequestId}");
        Assert.That((await detail.Content.ReadFromJsonAsync<RentalConfirmationResponse>())?.NeedsMoreInformationReason,
            Is.EqualTo("Check move-in date"));
        using var resubmitted = await SendAsync(_owner, Guid.NewGuid(), $"/{initial.RequestId}/resubmit",
            roomId: "room-b", version: 1, omitFile: true);
        Assert.That(resubmitted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Inbox(_reviewer)).Items.Single().SubmissionVersion, Is.EqualTo(2));
        using var stale = await Decide(_reviewer, 1, "confirm");
        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var staleContract = await GetAsync(_reviewer, agreement + "1");
        Assert.That(staleContract.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        var competing = await Task.WhenAll(Decide(_reviewer, 2, "confirm"), Decide(_reviewer, 2, "reject", "Room mismatch"));
        Assert.That(competing.Select(result => result.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        foreach (var result in competing)
            result.Dispose();

        Assert.That((await Inbox(_owner)).Items.Select(item => item.SubmissionVersion), Is.EquivalentTo(new[] { 1, 2 }));
        Assert.That((await ListAsync(_owner)).Items.Single(item => item.RequestId == unrelated.RequestId).Status,
            Is.EqualTo(RentalConfirmationRequest.AwaitingAssignment));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReconcileAssignments_RoutesWaitingAndTransfersPendingWithoutChangingVersionOrLeakingContract(bool legacyRequest)
    {
        const string reviews = "/api/v1/landlord/rental-confirmation-requests";
        const string inbox = "/api/v1/notifications";
        var registration = Routing.Properties["property-a"].Buildings["east"];
        registration.Authorized = false;
        var original = await CreateAsync(_owner, Guid.NewGuid(), "room-b");
        var replacementReviewer = await CreateUserAsync(UserRole.Landlord);
        var path = $"{reviews}/{original.RequestId}";
        var contract = path + "/contract?expectedSubmissionVersion=1";
        Assert.That(original.Status, Is.EqualTo(RentalConfirmationRequest.AwaitingAssignment));
        if (legacyRequest)
        {
            var container = _factory.CosmosDb.RentalConfirmations;
            var id = original.RequestId.ToString("N");
            var partition = _owner.ToString("N");
            var stored = (await container.ReadItemAsync(id, partition))!;
            var legacy = stored with
            {
                Status = null,
                RoomId = null,
                Request = stored.Request! with { Status = RentalConfirmationRequest.PendingConfirmation, UnitLabel = null }
            };
            await container.ReplaceItemAsync(legacy, id, partition, stored.ETag);
        }

        async Task Reconcile()
        {
            using var scope = _host.Services.CreateScope();
            var workers = scope.ServiceProvider.GetRequiredService<RentalAssignmentReconciler>();
            Assert.That(await workers.ReconcilePageAsync(null, CancellationToken.None), Is.Null);
        }

        async Task<RentalInboxItem[]> Inbox(Guid reviewer)
        {
            using var response = await GetAsync(reviewer, inbox);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<RentalWorkspacePage<RentalInboxItem>>())!.Items.ToArray();
        }

        Assert.That(await Inbox(_reviewer), Is.Empty);
        await Reconcile();
        Assert.That((await ListAsync(_owner)).Items.Single().Status, Is.EqualTo(RentalConfirmationRequest.AwaitingAssignment));
        Assert.That(await Inbox(_reviewer), Is.Empty);
        registration.Authorized = true;
        await Reconcile();
        Assert.That((await Inbox(_reviewer)).Single().SubmissionVersion, Is.EqualTo(1));
        using var first = await GetAsync(_reviewer, contract);
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        registration.LandlordUserId = replacementReviewer;
        using var revoked = await GetAsync(_reviewer, contract);
        Assert.That(revoked.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        await Reconcile();
        await Reconcile();
        Assert.That(await Inbox(_reviewer), Is.Empty);
        var notice = (await Inbox(replacementReviewer)).Single();
        Assert.That(notice.RequestId, Is.EqualTo(original.RequestId));
        Assert.That(notice.SubmissionVersion, Is.EqualTo(1));
        Assert.That(notice.ReadAt, Is.Null);
        using var granted = await GetAsync(replacementReviewer, contract);
        Assert.That(await granted.Content.ReadAsByteArrayAsync(), Is.EqualTo(Png));

        registration.Authorized = false;
        await Reconcile();
        Assert.That(await Inbox(replacementReviewer), Is.Empty);
        Assert.That((await ListAsync(_owner)).Items.Single().Status, Is.EqualTo(RentalConfirmationRequest.AwaitingAssignment));
        registration.Authorized = true;
        await Reconcile();
        Assert.That((await ListAsync(_owner)).Items.Single().Status, Is.EqualTo(RentalConfirmationRequest.PendingConfirmation));
        Assert.That((await Inbox(replacementReviewer)).Single().SubmissionVersion, Is.EqualTo(original.SubmissionVersion));
    }

    private async Task MarkNeedsInformationAsync(Guid requestId)
    {
        var id = requestId.ToString("N");
        var partition = _owner.ToString("N");
        var container = _factory.CosmosDb.RentalConfirmations;
        var document = (await container.ReadItemAsync(id, partition))!;
        var needsInfo = document with
        {
            Status = RentalConfirmationRequest.NeedsMoreInformation,
            Request = document.Request! with { Status = RentalConfirmationRequest.NeedsMoreInformation }
        };
        await container.ReplaceItemAsync(needsInfo, id, partition, document.ETag);
    }

    private async Task<RentalConfirmationResponse> CreateAsync(Guid owner, Guid key, string roomId = "room-a")
    {
        using var response = await SendAsync(owner, key, roomId: roomId);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        Assert.That(response.Headers.Location, Is.Not.Null);
        return (await response.Content.ReadFromJsonAsync<RentalConfirmationResponse>())!;
    }

    private async Task<RentalConfirmationPageResponse> ListAsync(Guid userId, string suffix = "")
    {
        using var response = await GetAsync(userId, Route + suffix);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RentalConfirmationPageResponse>())!;
    }

    private async Task<HttpResponseMessage> GetAsync(Guid userId, string route)
    {
        using var request = Authorized(HttpMethod.Get, route, userId);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAsync(
        Guid userId, Guid key, string suffix = "", string roomId = "room-a", string date = "2020-01-01",
        byte[]? bytes = null, string mediaType = "image/png", int? version = null, bool omitFile = false)
    {
        using var request = Authorized(HttpMethod.Post, Route + suffix, userId);
        request.Headers.Add("Idempotency-Key", key.ToString());
        var form = new MultipartFormDataContent();
        request.Content = form;
        form.Add(new StringContent(roomId), "roomId");
        form.Add(new StringContent(date), "moveInDate");
        if (version.HasValue)
            form.Add(new StringContent(version.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), "expectedSubmissionVersion");
        if (!omitFile)
        {
            var file = new ByteArrayContent(bytes ?? Png);
            file.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            form.Add(file, "contract", "private-contract");
        }
        return await _client.SendAsync(request);
    }

    private async Task<Guid> CreateUserAsync(UserRole role)
    {
        using var scope = _host.Services.CreateScope();
        var services = scope.ServiceProvider;
        var now = DateTimeOffset.UtcNow;
        var email = EmailAddress.Create($"{Guid.NewGuid():N}@example.com");
        var user = role == UserRole.Admin
            ? User.ProvisionAdminUser(email, "test-hash", now)
            : User.RegisterLocalUser(email, "test-hash", role, now);
        if (role != UserRole.Admin)
        {
            user.AcceptTerms(AuthWebApplicationFactory.TestTermsVersion, now);
            user.AcceptPrivacy(AuthWebApplicationFactory.TestPrivacyVersion, now);
            user.ConfirmAge18Plus(now);
        }
        await services.GetRequiredService<IUserRepository>().AddAsync(user);
        await services.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        _tokens.Add(user.Id, services.GetRequiredService<ITokenService>().GenerateAccessToken(user, now).Token);
        return user.Id;
    }

    private HttpRequestMessage Authorized(HttpMethod method, string path, Guid userId) => new(method, path)
    {
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _tokens[userId]) }
    };

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string field, string code)
    {
        using (response)
        {
            Assert.That(response.StatusCode, Is.EqualTo(status), await response.Content.ReadAsStringAsync());
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(body.GetProperty("errors").GetProperty(field)[0].GetString(), Is.EqualTo(code));
        }
    }

    private sealed class TestContractStorage : IRentalContractStorage
    {
        private int _pausedUploads;
        public ConcurrentDictionary<string, byte[]> Documents { get; } = new();
        public TaskCompletionSource UploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondPausedUploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ResumeUpload { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailUpload { get; set; }
        public bool PauseUploads { get; set; }

        public async Task StoreAsync(string blobKey, string mediaType, byte[] content, CancellationToken cancellationToken)
        {
            if (PauseUploads)
            {
                UploadStarted.TrySetResult();
                if (Interlocked.Increment(ref _pausedUploads) == 2)
                    SecondPausedUploadStarted.TrySetResult();
                await ResumeUpload.Task.WaitAsync(cancellationToken);
            }
            if (FailUpload)
                throw new RentalConfirmationException(503, "storage_unavailable");
            Assert.That(Documents.TryAdd(blobKey, content), Is.True);
        }

        public Task<Stream> OpenAsync(string blobKey, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(Documents[blobKey], writable: false));

        public Task DeleteAsync(string blobKey, CancellationToken cancellationToken)
        {
            Documents.TryRemove(blobKey, out _);
            return Task.CompletedTask;
        }
    }
}
