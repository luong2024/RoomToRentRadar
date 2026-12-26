using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Infrastructure.Services;
using RoomToRentRadar.Models.RentalConfirmations;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Services.RentalConfirmations;
using RoomToRentRadar.Services.RoomDetails;
using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadarUnitTests.Features.RentalConfirmations;

[TestFixture]
public sealed class RentalConfirmationUiTests
{
    private static readonly RentalUpload Contract = new("contract.pdf", "application/pdf", [1, 2, 3]);
    private static readonly RentalRoom Room = new("room A", "Room A", "10 Main Street", null);

    [TestCase(AppRoutes.RentalConfirmationForm + "?roomId=room%20A")]
    [TestCase(AppRoutes.RentalConfirmationHistory)]
    [TestCase(AppRoutes.RentalConfirmationDetail)]
    public void RentalRoute_AllowsOnlyStudentAndKeepsLoginTarget(string route)
    {
        var guard = new RouteGuardService();
        var student = new AuthUser(Guid.NewGuid(), "student@test.com", "STUDENT", "LOCAL", true);
        Assert.That(guard.EvaluateRouteAccess(route, null), Is.EqualTo(RouteAccessStatus.RequiresAuthentication));
        Assert.That(guard.EvaluateRouteAccess(route, student with { Role = "LANDLORD" }),
            Is.EqualTo(RouteAccessStatus.AccessDeniedRoleMismatch));
        Assert.That(guard.EvaluateRouteAccess(route, student), Is.EqualTo(RouteAccessStatus.Allowed));
        Assert.That(guard.ResolvePostLoginRedirectRoute(route, student), Is.EqualTo(route));
    }

    [TestCase(false, TestName = "HistoryReturnWithoutQuery_KeepsDraftAndRetryKey")]
    [TestCase(true, TestName = "HistoryReturnWithRepeatedRoomQuery_KeepsDraftAndRetryKey")]
    public async Task CancelPickerAndTimeout_KeepFileAndReuseTheSameSubmissionKey(bool replayRoomQuery)
    {
        var service = new Mock<IRentalConfirmationService>();
        var picker = new Mock<IRentalContractPicker>();
        picker.SetupSequence(p => p.PickAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Contract).ReturnsAsync((RentalUpload?)null);
        var result = NewRequest();
        var dispatched = new List<RentalSubmission>();
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .Returns((RentalSubmission submission, CancellationToken _) =>
            {
                dispatched.Add(submission);
                return dispatched.Count == 1
                    ? Task.FromException<RentalConfirmation>(new TaskCanceledException())
                    : Task.FromResult(result);
            });
        var navigation = new Mock<INavigationService>();
        navigation.Setup(n => n.GoToAsync(AppRoutes.RentalConfirmationHistory)).Returns(Task.CompletedTask);
        navigation.Setup(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>())).Returns(Task.CompletedTask);
        var vm = await OpenFormAsync(service, picker, navigation);
        Assert.That(vm.Room?.RoomId, Is.EqualTo(Room.RoomId));

        await vm.ChooseFileCommand.ExecuteAsync(null);
        var moveInDate = vm.Today.AddDays(-1);
        vm.MoveInDate = moveInDate;
        await vm.ChooseFileCommand.ExecuteAsync(null);
        Assert.That(vm.Upload, Is.SameAs(Contract));
        await vm.SubmitCommand.ExecuteAsync(null);

        await vm.OpenHistoryCommand.ExecuteAsync(null);
        vm.Deactivate();
        vm.ApplyQueryAttributes(replayRoomQuery
            ? new Dictionary<string, object> { ["roomId"] = Uri.EscapeDataString(Room.RoomId) }
            : new Dictionary<string, object>());
        vm.Activate();
        await vm.LoadFormCommand.ExecuteAsync(null);

        Assert.That(vm.Upload, Is.SameAs(Contract));
        Assert.That(vm.MoveInDate, Is.EqualTo(moveInDate));
        Assert.That(vm.CanChangeDraft, Is.False);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.That(dispatched, Has.Count.EqualTo(2));
        Assert.That(dispatched[0], Is.EqualTo(dispatched[1]));
        Assert.That(dispatched[0].Key, Is.Not.EqualTo(Guid.Empty));
        navigation.Verify(n => n.GoToAsync($"../{AppRoutes.RentalConfirmationDetail}?requestId={result.RequestId:D}",
            It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    [Test]
    public async Task TimeoutThenBack_ReopenedFormRetriesOriginalSubmission()
    {
        var session = StudentSession();
        var pending = new PendingRentalSubmissions(session);
        var service = new Mock<IRentalConfirmationService>();
        var picker = new Mock<IRentalContractPicker>();
        picker.Setup(p => p.PickAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Contract);
        var navigation = new Mock<INavigationService>();
        var dispatched = new List<RentalSubmission>();
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .Callback<RentalSubmission, CancellationToken>((attempt, _) => dispatched.Add(attempt))
            .Returns(() => dispatched.Count == 1
                ? Task.FromException<RentalConfirmation>(new TaskCanceledException())
                : Task.FromResult(NewRequest()));
        var first = await OpenFormAsync(service, picker, navigation, session: session, pending: pending);
        await first.ChooseFileCommand.ExecuteAsync(null);
        first.MoveInDate = first.Today.AddDays(-1);
        await first.SubmitCommand.ExecuteAsync(null);
        first.Deactivate();

        var reopened = await OpenFormAsync(service, picker, navigation, session: session, pending: pending);
        Assert.That(reopened.Upload, Is.SameAs(Contract));
        Assert.That(reopened.MoveInDate, Is.EqualTo(first.MoveInDate));
        Assert.That(reopened.CanChangeDraft, Is.False);
        await reopened.SubmitCommand.ExecuteAsync(null);

        Assert.That(dispatched, Has.Count.EqualTo(2));
        Assert.That(dispatched[1], Is.EqualTo(dispatched[0]));
        Assert.That(pending.Find(Room.RoomId, null), Is.Null);
    }

    [Test]
    public void PendingUpload_IsDiscardedWhenTheSameAccountStartsANewSession()
    {
        var session = Mock.Get(StudentSession());
        var user = session.Object.CurrentUser!;
        var epoch = 1L;
        session.SetupGet(s => s.SessionEpoch).Returns(() => epoch);
        var pending = new PendingRentalSubmissions(session.Object);
        var attempt = new RentalSubmission(Guid.NewGuid(), null, Room.RoomId, new DateOnly(2026, 1, 1),
            null, Contract, user.Id, epoch);
        pending.Save(Room.RoomId, null, attempt);
        Assert.That(pending.Find(Room.RoomId, null), Is.SameAs(attempt));

        epoch++;
        session.Raise(s => s.CurrentUserChanged += null, session.Object, user);
        Assert.That(pending.Find(Room.RoomId, null), Is.Null);
    }

    [Test]
    public async Task RetryValidationRejection_UnlocksDraftAndUsesNewKeyForReplacement()
    {
        var service = new Mock<IRentalConfirmationService>();
        var picker = new Mock<IRentalContractPicker>();
        var replacement = new RentalUpload("replacement.pdf", "application/pdf", [4, 5, 6]);
        picker.SetupSequence(p => p.PickAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Contract).ReturnsAsync(replacement);
        var dispatched = new List<RentalSubmission>();
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .Callback<RentalSubmission, CancellationToken>((attempt, _) => dispatched.Add(attempt))
            .Returns(() => dispatched.Count switch
            {
                1 => Task.FromException<RentalConfirmation>(new TaskCanceledException()),
                2 => Task.FromException<RentalConfirmation>(new RentalRequestException(HttpStatusCode.TooManyRequests)),
                3 => Task.FromException<RentalConfirmation>(new RentalRequestException(HttpStatusCode.BadRequest,
                    "validation_failed", new Dictionary<string, string[]> { ["contract"] = ["unreadable_file"] })),
                _ => Task.FromResult(NewRequest())
            });
        service.Setup(s => s.CloseSubmissionAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RentalConfirmation?)null);
        var vm = await OpenFormAsync(service, picker, new Mock<INavigationService>());
        await vm.ChooseFileCommand.ExecuteAsync(null);
        vm.MoveInDate = vm.Today.AddDays(-1);
        await vm.SubmitCommand.ExecuteAsync(null);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.CanChangeDraft, Is.False);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.That(vm.CanChangeDraft, Is.True);
        Assert.That(vm.FileError, Is.Not.Null);
        await vm.ChooseFileCommand.ExecuteAsync(null);
        vm.MoveInDate = vm.Today.AddDays(-2);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.That(dispatched, Has.Count.EqualTo(4));
        Assert.That(dispatched[2], Is.EqualTo(dispatched[0]));
        Assert.That(dispatched[3].Key, Is.Not.EqualTo(dispatched[0].Key));
        Assert.That(dispatched[3].Upload, Is.SameAs(replacement));
    }

    [Test]
    public async Task ConflictThenRefreshFailure_RetryLoadsNewVersionBeforeSubmittingAgain()
    {
        var original = NewRequest() with { Status = "needsMoreInformation", SubmissionVersion = 3 };
        var fresh = original with { SubmissionVersion = 4 };
        var service = new Mock<IRentalConfirmationService>();
        service.SetupSequence(s => s.GetDetailAsync(original.RequestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(original).ThrowsAsync(new HttpRequestException()).ReturnsAsync(fresh);
        service.SetupSequence(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RentalRequestException(HttpStatusCode.Conflict, "stale_version"))
            .ReturnsAsync(fresh with { Status = "pendingConfirmation" });
        var vm = await OpenFormAsync(service, new Mock<IRentalContractPicker>(), new Mock<INavigationService>(),
            new Dictionary<string, object> { ["requestId"] = original.RequestId.ToString("D") });
        vm.MoveInDate = vm.Today.AddDays(-2);
        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.That(vm.HasLoadError, Is.True);
        Assert.That(vm.CanEdit, Is.False);
        await vm.SubmitCommand.ExecuteAsync(null);
        service.Verify(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()), Times.Once);
        await vm.LoadFormCommand.ExecuteAsync(null);
        Assert.That(vm.HasLoadError, Is.False);
        Assert.That(vm.CanEdit, Is.True);
        await vm.SubmitCommand.ExecuteAsync(null);
        service.Verify(s => s.GetDetailAsync(original.RequestId, It.IsAny<CancellationToken>()), Times.Exactly(3));
        service.Verify(s => s.SubmitAsync(It.Is<RentalSubmission>(p => p.ExpectedVersion == 4 &&
            p.MoveInDate == DateOnly.FromDateTime(vm.Today.AddDays(-2))), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ProxyRejectionAfterTimeout_UnlocksOnlyAfterServerClosesKey()
    {
        var service = new Mock<IRentalConfirmationService>();
        service.SetupSequence(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TaskCanceledException())
            .ThrowsAsync(new RentalRequestException(HttpStatusCode.RequestEntityTooLarge))
            .ThrowsAsync(new RentalRequestException(HttpStatusCode.RequestEntityTooLarge));
        service.SetupSequence(s => s.CloseSubmissionAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RentalRequestException(HttpStatusCode.Conflict, "submission_in_progress"))
            .ReturnsAsync((RentalConfirmation?)null);
        var picker = new Mock<IRentalContractPicker>();
        picker.Setup(p => p.PickAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Contract);
        var vm = await OpenFormAsync(service, picker, new Mock<INavigationService>());
        await vm.ChooseFileCommand.ExecuteAsync(null);
        vm.MoveInDate = vm.Today.AddDays(-1);
        await vm.SubmitCommand.ExecuteAsync(null);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.CanChangeDraft, Is.False);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.CanChangeDraft, Is.True);
        Assert.That(vm.FileError, Is.Not.Null);
    }

    [Test]
    public async Task HistoryChecksReceipt_ReleasesUploadAndOffersSavedRequest()
    {
        var session = StudentSession();
        var pending = new PendingRentalSubmissions(session);
        var service = new Mock<IRentalConfirmationService>();
        var result = NewRequest();
        var attempt = new RentalSubmission(Guid.NewGuid(), null, Room.RoomId, result.MoveInDate,
            null, Contract, session.CurrentUser!.Id, session.SessionEpoch);
        pending.Save(Room.RoomId, null, attempt);
        service.Setup(s => s.GetHistoryAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RentalConfirmationPage([result], null));
        service.SetupSequence(s => s.FindSubmissionResultAsync(attempt, It.IsAny<CancellationToken>()))
            .ReturnsAsync((RentalConfirmation?)null).ReturnsAsync(result);
        var navigation = new Mock<INavigationService>();
        var vm = await OpenFormAsync(service, new Mock<IRentalContractPicker>(), navigation, session: session, pending: pending);
        vm.Deactivate();
        var history = new RentalConfirmationHistoryViewModel(service.Object, navigation.Object, session, pending);
        history.Activate();
        await history.RefreshCommand.ExecuteAsync(null);
        Assert.That(pending.Find(Room.RoomId, null), Is.SameAs(attempt));
        await history.RefreshCommand.ExecuteAsync(null);
        Assert.That(pending.Find(Room.RoomId, null), Is.Null);

        vm.Activate();
        await vm.LoadFormCommand.ExecuteAsync(null);
        Assert.That(vm.Upload, Is.Null);
        Assert.That(vm.HasSavedRequest, Is.True);
        await vm.OpenSavedRequestCommand.ExecuteAsync(null);
        navigation.Verify(n => n.GoToAsync($"../{AppRoutes.RentalConfirmationDetail}?requestId={result.RequestId:D}",
            It.IsAny<IDictionary<string, object>>()), Times.Once);
    }

    [Test]
    public async Task SavedRequestCanBeOpenedAgainAfterNavigationFailure()
    {
        var service = new Mock<IRentalConfirmationService>();
        var result = NewRequest();
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);
        var picker = new Mock<IRentalContractPicker>();
        picker.Setup(p => p.PickAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Contract);
        var navigation = new Mock<INavigationService>();
        var route = $"../{AppRoutes.RentalConfirmationDetail}?requestId={result.RequestId:D}";
        navigation.SetupSequence(n => n.GoToAsync(route, It.IsAny<IDictionary<string, object>>()))
            .ThrowsAsync(new InvalidOperationException()).Returns(Task.CompletedTask);
        var vm = await OpenFormAsync(service, picker, navigation);
        await vm.ChooseFileCommand.ExecuteAsync(null);
        vm.MoveInDate = vm.Today.AddDays(-1);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.HasSavedRequest, Is.True);
        Assert.That(vm.CanChangeDraft, Is.False);
        await vm.OpenSavedRequestCommand.ExecuteAsync(null);
        service.Verify(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()), Times.Once);
        navigation.Verify(n => n.GoToAsync(route, It.IsAny<IDictionary<string, object>>()), Times.Exactly(2));
    }

    [Test]
    public async Task FutureDateAndDoubleClick_OnlyDispatchOneValidSubmission()
    {
        var service = new Mock<IRentalConfirmationService>();
        var picker = new Mock<IRentalContractPicker>();
        picker.Setup(p => p.PickAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Contract);
        var pending = new TaskCompletionSource<RentalConfirmation>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>())).Returns(pending.Task);
        var navigation = new Mock<INavigationService>();
        navigation.Setup(n => n.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>())).Returns(Task.CompletedTask);
        var vm = await OpenFormAsync(service, picker, navigation);
        await vm.ChooseFileCommand.ExecuteAsync(null);
        vm.MoveInDate = vm.Today.AddDays(1);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.DateError, Is.Not.Null);
        service.Verify(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()), Times.Never);

        vm.MoveInDate = vm.Today.AddDays(-1);
        var first = vm.SubmitCommand.ExecuteAsync(null);
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.That(vm.ShouldBlockNavigation(), Is.True);
        pending.TrySetResult(NewRequest());
        await first;
        service.Verify(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(true, TestName = "ResubmitFromDetail_PopsToSameRequest")]
    [TestCase(false, TestName = "ResubmitAfterLogin_ReplacesFormWithRequestDetail")]
    public async Task ResubmitWithoutReplacement_UsesCurrentIdAndVersion(bool fromDetail)
    {
        var request = NewRequest() with { Status = "needsMoreInformation", SubmissionVersion = 3 };
        var updated = request with { Status = "pendingConfirmation", SubmissionVersion = 4 };
        var service = new Mock<IRentalConfirmationService>();
        service.Setup(s => s.GetDetailAsync(request.RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        service.Setup(s => s.SubmitAsync(It.IsAny<RentalSubmission>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(updated);
        var navigation = new Mock<INavigationService>();
        var formQuery = new Dictionary<string, object> { ["requestId"] = request.RequestId.ToString("D") };
        if (fromDetail)
        {
            var formRoute = $"{AppRoutes.RentalConfirmationForm}?requestId={request.RequestId:D}";
            navigation.Setup(n => n.GoToAsync(formRoute, It.IsAny<IDictionary<string, object>>()))
                .Callback<string, IDictionary<string, object>>((_, parameters) =>
                {
                    foreach (var (key, value) in parameters)
                        formQuery.Add(key, value);
                }).Returns(Task.CompletedTask);
            var detail = new RentalConfirmationDetailViewModel(service.Object, navigation.Object, StudentSession());
            detail.ApplyQueryAttributes(formQuery);
            detail.Activate();
            await detail.RefreshCommand.ExecuteAsync(null);
            await detail.OpenResubmitCommand.ExecuteAsync(null);
        }

        var destination = fromDetail ? ".." : $"../{AppRoutes.RentalConfirmationDetail}?requestId={request.RequestId:D}";
        navigation.Setup(n => n.GoToAsync(destination, It.IsAny<IDictionary<string, object>>())).Returns(Task.CompletedTask);
        var vm = await OpenFormAsync(service, new Mock<IRentalContractPicker>(), navigation, formQuery);

        await vm.SubmitCommand.ExecuteAsync(null);

        service.Verify(s => s.SubmitAsync(It.Is<RentalSubmission>(payload => payload.RequestId == request.RequestId &&
            payload.ExpectedVersion == 3 && payload.Upload == null), It.IsAny<CancellationToken>()), Times.Once);
        navigation.Verify(n => n.GoToAsync(destination, It.Is<IDictionary<string, object>>(parameters =>
            Equals(parameters["rentalResult"], updated))), Times.Once);
    }

    [Test]
    public void MultipartRateLimit_SendsKeyAndPreservesRetryAfter()
    {
        var key = Guid.NewGuid();
        using var client = new HttpClient(new CallbackHandler(async request =>
        {
            Assert.That(request.Headers.GetValues("Idempotency-Key"), Is.EqualTo(new[] { key.ToString("D") }));
            var fields = await request.Content!.ReadAsStringAsync();
            Assert.That(fields, Does.Contain("moveInDate").And.Contain("2026-01-01").And.Contain("application/pdf"));
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(20)) },
                Content = JsonContent.Create(new { status = 429 }, mediaType: new MediaTypeHeaderValue("application/problem+json"))
            };
        })) { BaseAddress = new Uri("https://example.test/") };
        var service = new RentalConfirmationService(client);
        var failure = Assert.ThrowsAsync<RentalRequestException>(() => service.SubmitAsync(
            new RentalSubmission(key, null, Room.RoomId, new DateOnly(2026, 1, 1), null, Contract), CancellationToken.None));
        Assert.That(failure!.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(failure.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(20)));
    }

    [Test]
    public void SessionBoundUpload_StopsBeforeSendingIfAccountChangesDuringTokenRead()
    {
        var owner = new AuthUser(Guid.NewGuid(), "first@test.com", "STUDENT", "LOCAL", true);
        var other = new AuthUser(Guid.NewGuid(), "second@test.com", "STUDENT", "LOCAL", true);
        var current = owner;
        long epoch = 1;
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(() => current);
        session.SetupGet(s => s.SessionEpoch).Returns(() => epoch);
        session.Setup(s => s.GetAccessTokenAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            current = other;
            epoch++;
            return Task.FromResult<string?>("other-account-token");
        });
        var sends = 0;
        using var client = new HttpClient(new AuthenticationHeaderHandler(session.Object,
            new CallbackHandler(_ =>
            {
                sends++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
            }))) { BaseAddress = new Uri("https://example.test/") };
        var service = new RentalConfirmationService(client);

        Assert.CatchAsync<OperationCanceledException>(() => service.SubmitAsync(
            new RentalSubmission(Guid.NewGuid(), null, Room.RoomId, new DateOnly(2026, 1, 1), null, Contract,
                owner.Id, 1), CancellationToken.None));
        Assert.That(sends, Is.Zero);
    }

    [Test]
    public async Task History_WhenNextPageFails_RetryKeepsRowsAndReusesCursor()
    {
        var first = NewRequest();
        var second = NewRequest();
        var service = new Mock<IRentalConfirmationService>();
        service.Setup(s => s.GetHistoryAsync(null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RentalConfirmationPage([first], "next"));
        service.SetupSequence(s => s.GetHistoryAsync("next", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException())
            .ReturnsAsync(new RentalConfirmationPage([second], null));
        var session = StudentSession();
        var vm = new RentalConfirmationHistoryViewModel(service.Object, Mock.Of<INavigationService>(), session,
            new PendingRentalSubmissions(session));
        vm.Activate();

        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(vm.Items.Select(item => item.RequestId), Is.EqualTo(new[] { first.RequestId }));
        Assert.That(vm.HasLoadError, Is.True);
        await vm.RetryCommand.ExecuteAsync(null);
        Assert.That(vm.Items.Select(item => item.RequestId), Is.EqualTo(new[] { first.RequestId, second.RequestId }));
        Assert.That(vm.HasMore, Is.False);
    }

    [Test]
    public async Task Detail_DisplaysReasonAndAppliesConfirmedResubmissionWithoutRefetching()
    {
        var request = NewRequest() with
        {
            Status = "needsMoreInformation", NeedsMoreInformationReason = "Upload the signed page"
        };
        var updated = request with
        {
            Status = "pendingConfirmation", SubmissionVersion = 2, NeedsMoreInformationReason = null
        };
        var service = new Mock<IRentalConfirmationService>();
        service.Setup(s => s.GetDetailAsync(request.RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        var vm = new RentalConfirmationDetailViewModel(service.Object, Mock.Of<INavigationService>(), StudentSession());
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = request.RequestId.ToString("D") });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.That(vm.ReasonText, Is.EqualTo(request.NeedsMoreInformationReason));

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["rentalResult"] = updated });
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.That(vm.Request, Is.EqualTo(updated));
        Assert.That(vm.CanResubmit, Is.False);
        Assert.That(vm.HasReason, Is.False);
        Assert.That(vm.HasStatusHelp, Is.True);
        service.Verify(s => s.GetDetailAsync(request.RequestId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("awaitingAssignment", null, null, false, null, false, true)]
    [TestCase("pendingConfirmation", null, null, false, null, false, true)]
    [TestCase("confirmed", null, null, true, null, false, false)]
    [TestCase("rejected", "Old supplement reason", "Room mismatch", true, "Room mismatch", false, false)]
    [TestCase("rejected", "Old supplement reason", " ", false, null, false, false)]
    [TestCase("needsMoreInformation", null, "Upload the signed page", true, "Upload the signed page", true, false)]
    [TestCase("needsMoreInformation", "Old reason", "Update the move-in date", true, "Update the move-in date", true, false)]
    [TestCase("needsMoreInformation", "Legacy reason", null, false, "Legacy reason", true, false)]
    [TestCase("futureStatus", "Old reason", "Another reason", false, null, false, false)]
    public async Task Detail_DisplaysOutcomeForTheCurrentRequest(string status, string? legacyReason,
        string? decisionReason, bool decided, string? displayReason, bool canResubmit, bool hasStatusHelp)
    {
        var request = NewRequest() with
        {
            Status = status,
            NeedsMoreInformationReason = legacyReason,
            DecisionReason = decisionReason,
            DecisionAt = decided ? new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero) : null
        };
        var service = new Mock<IRentalConfirmationService>();
        service.Setup(s => s.GetDetailAsync(request.RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        var vm = new RentalConfirmationDetailViewModel(service.Object, Mock.Of<INavigationService>(), StudentSession());
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = request.RequestId });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.StatusText, Is.EqualTo(RentalHistoryItem.StatusText(request.RequestStatus)));
            Assert.That(vm.HasStatusHelp, Is.EqualTo(hasStatusHelp));
            Assert.That(vm.ReasonText, Is.EqualTo(displayReason));
            Assert.That(vm.HasReason, Is.EqualTo(displayReason is not null));
            Assert.That(vm.HasDecision, Is.EqualTo(decided));
            Assert.That(vm.DecisionAtText, Is.EqualTo(request.DecisionAt?.ToLocalTime().ToString("g")));
            Assert.That(vm.CanResubmit, Is.EqualTo(canResubmit));
        });
    }

    [TestCase("STUDENT", "rentalDecisionRecorded", AppRoutes.RentalConfirmationDetail)]
    [TestCase("LANDLORD", "rentalReviewRequested", AppRoutes.RentalReviewDetail)]
    public async Task Inbox_MarksReadAndOpensTheCorrectScreenForEachRole(string role, string kind, string route)
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.test", role, "LOCAL", true);
        var session = new Mock<IAuthSessionState>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(user);
        session.SetupGet(s => s.SessionEpoch).Returns(4);
        var stamp = ((Guid?)user.Id, 4L);
        var item = new RentalInboxItem("notice", kind, Guid.NewGuid(), 2, DateTimeOffset.UtcNow, null);
        var service = new Mock<IRentalWorkspaceService>(MockBehavior.Strict);
        service.Setup(s => s.GetInboxAsync(null, stamp, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RentalWorkspacePage<RentalInboxItem>([item], null));
        service.Setup(s => s.GetUnreadCountAsync(stamp, It.IsAny<CancellationToken>())).ReturnsAsync(new RentalUnreadCount(1));
        service.Setup(s => s.MarkReadAsync(item.Id, stamp, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var navigation = new Mock<INavigationService>();
        var vm = new RentalInboxViewModel(service.Object, navigation.Object, session.Object);

        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.That(vm.UnreadCount, Is.EqualTo(1));
        await vm.OpenCommand.ExecuteAsync(vm.Items.Single());

        service.Verify(s => s.MarkReadAsync(item.Id, stamp, It.IsAny<CancellationToken>()), Times.Once);
        navigation.Verify(n => n.GoToAsync($"{route}?requestId={item.RequestId:D}&notificationVersion=2"), Times.Once);
        var guard = new RouteGuardService();
        Assert.That(guard.EvaluateRouteAccess(AppRoutes.RentalInbox, user), Is.EqualTo(RouteAccessStatus.Allowed));
        Assert.That(guard.EvaluateRouteAccess(AppRoutes.RentalReviewDetail, user),
            Is.EqualTo(role == "LANDLORD" ? RouteAccessStatus.Allowed : RouteAccessStatus.AccessDeniedRoleMismatch));
    }

    [Test]
    public async Task Review_WhenDecisionConflicts_RefreshesVersionAndRequiresAnotherAction()
    {
        var user = new AuthUser(Guid.NewGuid(), "owner@example.test", "LANDLORD", "LOCAL", true);
        var session = new Mock<IAuthSessionState>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(user);
        var stamp = ((Guid?)user.Id, 0L);
        var service = new Mock<IRentalWorkspaceService>(MockBehavior.Strict);
        var first = new RentalReview(Guid.NewGuid(), Room, new DateOnly(2026, 1, 1), DateTimeOffset.UtcNow,
            "pendingConfirmation", 4, "Tenant");
        service.SetupSequence(s => s.GetReviewAsync(first.RequestId, stamp, It.IsAny<CancellationToken>()))
            .ReturnsAsync(first)
            .ReturnsAsync(first with { SubmissionVersion = 5 });
        service.Setup(s => s.DecideAsync(first.RequestId, new RentalDecision(4, "reject", "Wrong date"), stamp,
            It.IsAny<CancellationToken>())).ThrowsAsync(new RentalRequestException(HttpStatusCode.Conflict, "stale_version"));
        var vm = new RentalReviewDetailViewModel(service.Object, session.Object);
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = first.RequestId });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);

        await vm.DecideCommand.ExecuteAsync("reject");
        Assert.That(vm.Review?.SubmissionVersion, Is.EqualTo(4));
        vm.Reason = "Wrong date";
        await vm.DecideCommand.ExecuteAsync("reject");

        Assert.That(vm.Review?.SubmissionVersion, Is.EqualTo(5));
        Assert.That(vm.DecisionError, Is.Not.Null);
        service.Verify(s => s.DecideAsync(first.RequestId, It.IsAny<RentalDecision>(), stamp, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ReviewerPreview_UsesTheOpenedVersionAndClearsWhenLeavingTheScreen()
    {
        var user = new AuthUser(Guid.NewGuid(), "reviewer@example.test", "LANDLORD", "LOCAL", true);
        var session = new Mock<IAuthSessionState>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(user);
        var stamp = ((Guid?)user.Id, 0L);
        var service = new Mock<IRentalWorkspaceService>(MockBehavior.Strict);
        var request = new RentalReview(Guid.NewGuid(), Room, new DateOnly(2026, 1, 1), DateTimeOffset.UtcNow,
            "pendingConfirmation", 4, "Tenant", new RentalContract("image/png", 3));
        service.Setup(s => s.GetReviewAsync(request.RequestId, stamp, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        service.Setup(s => s.GetReviewContractAsync(request.RequestId, 4, stamp, It.IsAny<CancellationToken>()))
            .ReturnsAsync([1, 2, 3]);
        var vm = new RentalReviewDetailViewModel(service.Object, session.Object);
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = request.RequestId });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.OpenContractCommand.ExecuteAsync(null);
        Assert.That(vm.HasContractPreview, Is.True);
        vm.Deactivate();
        Assert.That(vm.HasContractPreview, Is.False);
        service.Verify(s => s.GetReviewContractAsync(request.RequestId, 4, stamp, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ReviewerPreview_ReusesPdfBytesAndRetainsThePageAfterRenderFailure()
    {
        var user = new AuthUser(Guid.NewGuid(), "reviewer@example.test", "LANDLORD", "LOCAL", true);
        var session = new Mock<IAuthSessionState>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(user);
        var stamp = ((Guid?)user.Id, 0L);
        var service = new Mock<IRentalWorkspaceService>(MockBehavior.Strict);
        var request = new RentalReview(Guid.NewGuid(), Room, new DateOnly(2026, 1, 1), DateTimeOffset.UtcNow,
            "pendingConfirmation", 4, "Tenant", new RentalContract("application/pdf", 3));
        byte[] bytes = [1, 2, 3];
        service.Setup(s => s.GetReviewAsync(request.RequestId, stamp, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        service.Setup(s => s.GetReviewContractAsync(request.RequestId, 4, stamp, It.IsAny<CancellationToken>())).ReturnsAsync(bytes);
        var fail = true;
        var vm = new RentalReviewDetailViewModel(service.Object, session.Object, (_, content, page, _) =>
        {
            Assert.That(content, Is.SameAs(bytes));
            if (page == 1 && fail)
                throw new InvalidDataException();
            return Task.FromResult(new RentalContractPreview.Page([(byte)page], 2));
        });
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = request.RequestId });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);
        await vm.OpenContractCommand.ExecuteAsync(null);
        var first = vm.ContractImage;
        Assert.That(first, Is.Not.Null);
        await vm.NextContractPageCommand.ExecuteAsync(null);
        Assert.That(vm.ContractImage, Is.SameAs(first));
        Assert.That(vm.HasNextContractPage, Is.True);
        Assert.That(vm.PreviewError, Is.Not.Null);
        fail = false;
        await vm.NextContractPageCommand.ExecuteAsync(null);
        Assert.That(vm.ContractImage, Is.Not.SameAs(first));
        Assert.That(vm.HasPreviousContractPage, Is.True);
        Assert.That(vm.PreviewError, Is.Null);
        service.Verify(s => s.GetReviewContractAsync(request.RequestId, 4, stamp, It.IsAny<CancellationToken>()), Times.Once);

        vm.CloseContractCommand.Execute(null);
        await vm.OpenContractCommand.ExecuteAsync(null);
        service.Verify(s => s.GetReviewContractAsync(request.RequestId, 4, stamp, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task OldNotification_IdentifiesTheVersionWhenShowingTheLatestTenantRequest()
    {
        var current = NewRequest() with { SubmissionVersion = 2 };
        var service = new Mock<IRentalConfirmationService>();
        service.Setup(s => s.GetDetailAsync(current.RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(current);
        var vm = new RentalConfirmationDetailViewModel(service.Object, Mock.Of<INavigationService>(), StudentSession());
        vm.ApplyQueryAttributes(new Dictionary<string, object>
        {
            ["requestId"] = current.RequestId,
            ["notificationVersion"] = "1"
        });
        vm.Activate();
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.That(vm.NoticeText, Does.Contain("1").And.Contain("2"));
        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["requestId"] = current.RequestId });
        Assert.That(vm.NoticeText, Is.Null);
    }

    private static RentalConfirmation NewRequest() => new(Guid.NewGuid(), Room, new DateOnly(2026, 1, 1),
        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "pendingConfirmation", 1, new RentalContract("application/pdf", 3));

    private static async Task<RentalConfirmationFormViewModel> OpenFormAsync(
        Mock<IRentalConfirmationService> service, Mock<IRentalContractPicker> picker, Mock<INavigationService> navigation,
        IDictionary<string, object>? query = null, IAuthSessionState? session = null, PendingRentalSubmissions? pending = null)
    {
        var rooms = new Mock<IRoomDetailService>();
        rooms.Setup(s => s.GetRoomDetailAsync(Room.RoomId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RoomDetailModel { Id = Room.RoomId, Title = Room.Title });
        session ??= StudentSession();
        var vm = new RentalConfirmationFormViewModel(service.Object, picker.Object, rooms.Object, navigation.Object,
            session, pending ?? new PendingRentalSubmissions(session));
        vm.ApplyQueryAttributes(query ?? new Dictionary<string, object> { ["roomId"] = Uri.EscapeDataString(Room.RoomId) });
        vm.Activate();
        await vm.LoadFormCommand.ExecuteAsync(null);
        return vm;
    }

    private static IAuthSessionState StudentSession()
    {
        var session = new Mock<IAuthSessionState>();
        session.SetupGet(s => s.IsAuthenticated).Returns(true);
        session.SetupGet(s => s.CurrentUser).Returns(new AuthUser(Guid.NewGuid(), "student@test.com", "STUDENT", "LOCAL", true));
        return session.Object;
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            callback(request);
    }
}
