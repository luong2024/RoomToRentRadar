using System.Net;
using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.InspectionChecklists;
using RoomToRentRadar.Services.InspectionChecklists;
using RoomToRentRadar.ViewModels.InspectionChecklists;

namespace RoomToRentRadarUnitTests.Features.InspectionChecklists;

[TestFixture]
public sealed class InspectionChecklistViewModelTests
{
    private Mock<IInspectionChecklistService> _service = null!;
    private Mock<IAuthSessionState> _session = null!;
    private InspectionChecklistViewModel _vm = null!;
    private AuthUser? _user;
    private long _epoch;

    [SetUp]
    public void SetUp()
    {
        _user = new AuthUser(Guid.NewGuid(), "student@test.com", "STUDENT", "LOCAL", true);
        _epoch = 1;
        _session = new Mock<IAuthSessionState>();
        _session.SetupGet(s => s.CurrentUser).Returns(() => _user);
        _session.SetupGet(s => s.SessionEpoch).Returns(() => _epoch);
        _session.SetupGet(s => s.IsAuthenticated).Returns(() => _user is not null);
        _session.Setup(s => s.EnsureInitializedAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _service = new Mock<IInspectionChecklistService>();
        _service.Setup(s => s.GetAsync(It.IsAny<string>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string room, (Guid UserId, long Epoch) _, CancellationToken _) => InspectionChecklistServiceTests.Checklist(room));
        _vm = new InspectionChecklistViewModel(_service.Object, _session.Object, Mock.Of<INavigationService>());
        _vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-1", ["title"] = "Room%20A" });
    }

    [TearDown] public void TearDown() => _vm.Deactivate();

    [Test]
    public async Task Open_RestoresProgressAndNotesWithoutMarkingDirty()
    {
        await _vm.ActivateAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_vm.RoomTitle, Is.EqualTo("Room A"));
            Assert.That(_vm.Items, Has.Count.EqualTo(4));
            Assert.That(_vm.Progress, Is.EqualTo(.25));
            Assert.That(_vm.Items[0].Note, Is.EqualTo("Secure lock"));
            Assert.That(_vm.HasUnsavedChanges, Is.False);
            Assert.That(_vm.CanSave, Is.False);
        });
        _vm.Items[1].ToggleCommand.Execute(null);
        Assert.That(_vm.Progress, Is.EqualTo(.5));
        Assert.That(_vm.CanSave, Is.True);
        _vm.Items[1].ToggleCommand.Execute(null);
        Assert.That(_vm.HasUnsavedChanges, Is.False);
    }

    [Test]
    public async Task Save_SendsDirtyItemsAndUsesServerResponseAsNewBaseline()
    {
        var stored = InspectionChecklistServiceTests.Checklist();
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<SaveInspectionChecklistItem> updates, (Guid UserId, long Epoch) _, CancellationToken _) =>
            {
                Assert.That(updates, Is.EqualTo(new[] { new SaveInspectionChecklistItem("lighting", true, "New bulb") }));
                stored = stored with { Items = stored.Items.Select(i => i.Code == "lighting"
                    ? i with { IsCompleted = true, Note = "New bulb" } : i).ToArray() };
                return stored;
            });
        await _vm.ActivateAsync();
        _vm.Items[1].IsCompleted = true;
        _vm.Items[1].Note = "  New bulb  ";
        await _vm.SaveAsync();
        Assert.That(_vm.HasUnsavedChanges, Is.False);
        Assert.That(_vm.Items[0].Note, Is.EqualTo("Secure lock"));
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => stored);
        _vm.Deactivate();
        await _vm.ActivateAsync();
        Assert.That(_vm.Items[1].Note, Is.EqualTo("New bulb"));
        Assert.That(_vm.Progress, Is.EqualTo(.5));
    }

    [TestCase(HttpStatusCode.ServiceUnavailable, false)]
    [TestCase(HttpStatusCode.Conflict, true)]
    public async Task SaveFailure_KeepsDraftAndRequiresReloadAfterConflict(HttpStatusCode code, bool conflict)
    {
        await _vm.ActivateAsync();
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Save failed", null, code));
        _vm.Items[1].Note = "Keep my draft";
        await _vm.SaveAsync();
        Assert.Multiple(() =>
        {
            Assert.That(_vm.Items[1].Note, Is.EqualTo("Keep my draft"));
            Assert.That(_vm.HasUnsavedChanges, Is.True);
            Assert.That(_vm.HasError, Is.True);
            Assert.That(_vm.HasConflict, Is.EqualTo(conflict));
            Assert.That(_vm.CanSave, Is.EqualTo(!conflict));
            Assert.That(_vm.IsSaveAcknowledged, Is.False);
            Assert.That(_vm.SaveStatusText, Is.EqualTo(RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["Inspection_StatusError"]));
        });
        await _vm.ReloadAsync();
        Assert.That(_vm.HasConflict, Is.False);
        Assert.That(_vm.HasUnsavedChanges, Is.False);
    }

    [Test]
    public async Task SaveInFlight_DisablesEditingAndDoesNotSendDuplicateRequest()
    {
        var pending = new TaskCompletionSource<InspectionChecklistDto>();
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns(pending.Task);
        await _vm.ActivateAsync();
        _vm.Items[1].Note = "Draft";
        var save = _vm.SaveAsync();
        Assert.That(_vm.IsSaving, Is.True);
        Assert.That(_vm.Items.All(i => !i.IsEditable), Is.True);
        await _vm.SaveAsync();
        _service.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Once);
        pending.SetResult(InspectionChecklistServiceTests.Checklist());
        await save;
    }

    [Test]
    public async Task AccountSwitch_CancelsOldLoadAndIgnoresItsLateResponse()
    {
        var pending = new TaskCompletionSource<InspectionChecklistDto>();
        CancellationToken oldToken = default;
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns((string _, (Guid UserId, long Epoch) _, CancellationToken token) =>
            {
                if (oldToken == default) { oldToken = token; return pending.Task; }
                return Task.FromResult(InspectionChecklistServiceTests.Checklist() with
                { Items = InspectionChecklistServiceTests.Checklist().Items.Select(i => i with { IsCompleted = false, Note = null }).ToArray() });
            });
        var first = _vm.ActivateAsync();
        _user = _user! with { Id = Guid.NewGuid() };
        _epoch++;
        _session.Raise(s => s.CurrentUserChanged += null, _session.Object, _user);
        Assert.That(oldToken.IsCancellationRequested, Is.True);
        Assert.That(_vm.CompletedCount, Is.Zero);
        pending.SetResult(InspectionChecklistServiceTests.Checklist());
        await first;
        Assert.That(_vm.Items.All(i => i.Note == string.Empty), Is.True);
        Assert.That(_vm.CompletedCount, Is.Zero);
    }

    [Test]
    public async Task DeactivateDuringSave_CancelsAndIgnoresLateResultButKeepsDraft()
    {
        var pending = new TaskCompletionSource<InspectionChecklistDto>();
        CancellationToken saveToken = default;
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<SaveInspectionChecklistItem> _, (Guid UserId, long Epoch) _, CancellationToken token) => { saveToken = token; return pending.Task; });
        await _vm.ActivateAsync();
        _vm.Items[1].Note = "Unconfirmed draft";
        var save = _vm.SaveAsync();
        _vm.Deactivate();
        pending.SetResult(InspectionChecklistServiceTests.Checklist());
        await save;
        Assert.That(saveToken.IsCancellationRequested, Is.True);
        Assert.That(_vm.Items[1].Note, Is.EqualTo("Unconfirmed draft"));
        Assert.That(_vm.HasUnsavedChanges, Is.True);
    }

    [TestCase("LANDLORD")]
    [TestCase("ADMIN")]
    public async Task NonStudent_DoesNotFetchPrivateChecklist(string role)
    {
        _user = _user! with { Role = role };
        await _vm.ActivateAsync();
        _service.Verify(s => s.GetAsync(It.IsAny<string>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_vm.CanSave, Is.False);
    }

    [Test]
    public async Task NoteLimitAndClear_TrackMeaningfulChanges()
    {
        await _vm.ActivateAsync();
        var item = _vm.Items[0];
        item.Note = " Secure lock ";
        Assert.That(_vm.HasUnsavedChanges, Is.False);
        item.Note = new string('x', 500);
        Assert.That(_vm.CanSave, Is.True);
        item.Note += "x";
        Assert.That(_vm.CanSave, Is.False);
        item.Note = " ";
        Assert.That(item.ToUpdate().Note, Is.Null);
        Assert.That(_vm.CanSave, Is.True);
    }

    [Test]
    public async Task ReopenWithNewViewModel_RestoresSavedNoteAndCompletion()
    {
        var stored = InspectionChecklistServiceTests.Checklist();
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => stored);
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<SaveInspectionChecklistItem> updates, (Guid UserId, long Epoch) _, CancellationToken _) =>
            {
                stored = stored with { Items = stored.Items.Select(item =>
                    updates.SingleOrDefault(update => update.Code == item.Code) is { } update
                        ? item with { Note = update.Note, IsCompleted = update.IsCompleted } : item).ToArray() };
                return stored;
            });
        await _vm.ActivateAsync();
        _vm.Items[2].IsCompleted = true;
        _vm.Items[2].Note = "Good pressure";
        await _vm.SaveAsync();
        _vm.Deactivate();

        _vm = new InspectionChecklistViewModel(_service.Object, _session.Object, Mock.Of<INavigationService>());
        _vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-1" });
        await _vm.ActivateAsync();
        Assert.That(_vm.Items[2].IsCompleted, Is.True);
        Assert.That(_vm.Items[2].Note, Is.EqualTo("Good pressure"));
        Assert.That(_vm.Progress, Is.EqualTo(.5));
        Assert.That(_vm.HasUnsavedChanges, Is.False);
    }

    [TestCase(0, "0%")]
    [TestCase(1, "25%")]
    [TestCase(2, "50%")]
    [TestCase(3, "75%")]
    [TestCase(4, "100%")]
    public async Task ProgressPercentage_TracksEveryCompletionStep(int completed, string expected)
    {
        var resources = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance;
        var original = resources.CurrentCulture;
        try
        {
            resources.SetCulture(System.Globalization.CultureInfo.GetCultureInfo("en"));
            await _vm.ActivateAsync();
            var changes = new List<string?>();
            _vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
            for (var i = 0; i < _vm.Items.Count; i++) _vm.Items[i].IsCompleted = i < completed;
            Assert.That(_vm.ProgressPercentageText, Is.EqualTo(expected));
            Assert.That(_vm.Progress, Is.EqualTo(completed / 4d));
            _vm.Items[0].IsCompleted = !_vm.Items[0].IsCompleted;
            Assert.That(changes, Does.Contain(nameof(_vm.ProgressPercentageText)));
        }
        finally { resources.SetCulture(original); }
    }

    [Test]
    public async Task ProgressPercentage_UsesActualItemCountAndHandlesEmptyItems()
    {
        Assert.That(_vm.Progress, Is.Zero);
        Assert.That(_vm.IsSaveAcknowledged, Is.False);
        var response = InspectionChecklistServiceTests.Checklist();
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response with { Items = response.Items.Take(3).ToArray() });
        await _vm.ActivateAsync();
        Assert.That(_vm.Progress, Is.EqualTo(1d / 3));
        Assert.That(_vm.ProgressPercentageText, Does.Contain("33"));
        _vm.Items[0].IsCompleted = false;
        Assert.That(_vm.Progress, Is.Zero);
    }

    [Test]
    public async Task SaveAcknowledgement_IsNotShownWhileDirtyOrSaving()
    {
        var pending = new TaskCompletionSource<InspectionChecklistDto>();
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns(pending.Task);
        await _vm.ActivateAsync();
        Assert.That(_vm.IsSaveAcknowledged, Is.True);
        _vm.Items[1].Note = "Unsaved note";
        Assert.That(_vm.IsSaveAcknowledged, Is.False);
        var saving = _vm.SaveAsync();
        Assert.That(_vm.IsSaving, Is.True);
        Assert.That(_vm.IsSaveAcknowledged, Is.False);
        pending.SetResult(InspectionChecklistServiceTests.Checklist());
        await saving;
        Assert.That(_vm.IsSaveAcknowledged, Is.True);
    }

    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("An address that wraps onto multiple lines", true)]
    public void RoomContext_HidesOnlyMissingAddress(string address, bool visible)
    {
        _vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "another-room", ["address"] = address });
        Assert.That(_vm.HasRoomAddress, Is.EqualTo(visible));
    }

    [Test]
    public async Task LoadFailure_CanRetryWithoutShowingAnEmptyChecklist()
    {
        _service.SetupSequence(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Offline"))
            .ReturnsAsync(InspectionChecklistServiceTests.Checklist());
        await _vm.ActivateAsync();
        Assert.That(_vm.HasError, Is.True);
        Assert.That(_vm.HasItems, Is.False);
        Assert.That(_vm.CanSave, Is.False);
        await _vm.ReloadAsync();
        Assert.That(_vm.HasError, Is.False);
        Assert.That(_vm.Items, Has.Count.EqualTo(4));
    }

    [Test]
    public async Task ReloadFailure_PreservesDraftAndConflictUntilSuccessfulReload()
    {
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Do not lose this draft";
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Conflict", null, HttpStatusCode.Conflict));
        await _vm.SaveAsync();
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("Offline"));
        await _vm.ReloadAsync();
        Assert.That(_vm.Items[0].Note, Is.EqualTo("Do not lose this draft"));
        Assert.That(_vm.HasConflict, Is.True);
        Assert.That(_vm.CanSave, Is.False);
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ReturnsAsync(InspectionChecklistServiceTests.Checklist());
        await _vm.ReloadAsync();
        Assert.That(_vm.Items[0].Note, Is.EqualTo("Secure lock"));
        Assert.That(_vm.HasConflict, Is.False);
        Assert.That(_vm.HasUnsavedChanges, Is.False);
    }

    [Test]
    public async Task RoomSwitch_CancelsPreviousLoadAndIgnoresItsLateResponse()
    {
        var old = new TaskCompletionSource<InspectionChecklistDto>();
        CancellationToken oldToken = default;
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns((string _, (Guid UserId, long Epoch) _, CancellationToken token) => { oldToken = token; return old.Task; });
        var first = _vm.ActivateAsync();
        _vm.ApplyQueryAttributes(new Dictionary<string, object> { ["roomId"] = "room-2" });
        await _vm.ActivateAsync();
        _vm.Items[1].Note = "Room 2 draft";
        old.SetResult(InspectionChecklistServiceTests.Checklist());
        await first;
        Assert.That(oldToken.IsCancellationRequested, Is.True);
        Assert.That(_vm.RoomId, Is.EqualTo("room-2"));
        Assert.That(_vm.Items[1].Note, Is.EqualTo("Room 2 draft"));
    }

    [Test]
    public async Task AccountSwitchDuringSave_ClearsOldDraftAndIgnoresLateSave()
    {
        var oldSave = new TaskCompletionSource<InspectionChecklistDto>();
        CancellationToken saveToken = default;
        _service.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns((string _, IReadOnlyList<SaveInspectionChecklistItem> _, (Guid UserId, long Epoch) _, CancellationToken token) =>
            { saveToken = token; return oldSave.Task; });
        await _vm.ActivateAsync();
        _vm.Items[1].Note = "Tenant A private draft";
        var save = _vm.SaveAsync();
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ReturnsAsync(
            InspectionChecklistServiceTests.Checklist() with
            { Items = InspectionChecklistServiceTests.Checklist().Items.Select(i => i with { IsCompleted = false, Note = null }).ToArray() });
        _user = _user! with { Id = Guid.NewGuid() };
        _epoch++;
        _session.Raise(s => s.CurrentUserChanged += null, _session.Object, _user);
        oldSave.SetResult(InspectionChecklistServiceTests.Checklist());
        await save;
        Assert.That(saveToken.IsCancellationRequested, Is.True);
        Assert.That(_vm.Items.All(i => i.Note == string.Empty), Is.True);
        Assert.That(_vm.CompletedCount, Is.Zero);
        Assert.That(_vm.HasUnsavedChanges, Is.False);
    }

    [Test]
    public async Task Logout_ClearsPrivateDraftAndPreventsFurtherSaves()
    {
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Private draft";
        _user = null;
        _epoch++;
        _session.Raise(s => s.CurrentUserChanged += null, _session.Object, _user!);
        await _vm.SaveAsync();
        Assert.That(_vm.Items, Is.Empty);
        Assert.That(_vm.CanSave, Is.False);
        _service.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(), It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Save_BeforeSessionCallback_RejectsDraftFromEndedSession(bool sameUser)
    {
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Tenant A private draft";
        if (!sameUser) _user = _user! with { Id = Guid.NewGuid() };
        _epoch++;

        await _vm.SaveAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_vm.IsCurrentOwner, Is.False);
            Assert.That(_vm.CanEdit, Is.False);
            Assert.That(_vm.CanSave, Is.False);
            Assert.That(_vm.Items[0].Note, Is.EqualTo("Tenant A private draft"));
        });
        _service.Verify(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
            It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Activate_AfterUndeliveredSessionChange_DiscardsOldDraftBeforeLoading(bool sameUser)
    {
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Tenant A private draft";
        if (!sameUser) _user = _user! with { Id = Guid.NewGuid() };
        _epoch++;
        var newOwner = (_user!.Id, _epoch);
        _service.Setup(s => s.GetAsync("room-1", newOwner, It.IsAny<CancellationToken>()))
            .ReturnsAsync(InspectionChecklistServiceTests.Checklist() with
            { Items = InspectionChecklistServiceTests.Checklist().Items.Select(i => i with { Note = "Current session" }).ToArray() });

        await _vm.ActivateAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_vm.Items.All(i => i.Note == "Current session"), Is.True);
            Assert.That(_vm.HasUnsavedChanges, Is.False);
            Assert.That(_vm.IsCurrentOwner, Is.True);
            Assert.That(_vm.CanSave, Is.False);
        });
        _service.Verify(s => s.GetAsync("room-1", newOwner, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Save_BindsRequestToDraftOwnerAndIgnoresResultAfterSilentSessionChange()
    {
        var draftOwner = (_user!.Id, _epoch);
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Private draft";
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                draftOwner, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                _user = _user! with { Id = Guid.NewGuid() };
                _epoch++;
                return InspectionChecklistServiceTests.Checklist();
            });

        await _vm.SaveAsync();

        _service.Verify(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
            draftOwner, It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(_vm.Items[0].Note, Is.EqualTo("Private draft"));
        Assert.That(_vm.HasUnsavedChanges, Is.True);
        Assert.That(_vm.CanSave, Is.False);
    }

    [Test]
    public async Task Footer_BeforeLoadAndAfterFailedLoad_DoesNotClaimSaved()
    {
        var resources = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance;
        Assert.That(_vm.SaveStatusText, Is.EqualTo(resources["Inspection_StatusNotLoaded"]));
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Offline"));

        await _vm.ActivateAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_vm.HasItems, Is.False);
            Assert.That(_vm.HasError, Is.True);
            Assert.That(_vm.IsSaveAcknowledged, Is.False);
            Assert.That(_vm.SaveStatusText, Is.EqualTo(resources["Inspection_StatusError"]));
        });
    }

    [Test]
    public async Task Footer_AfterSavedChecklistReloadFails_ShowsErrorAndRetainsData()
    {
        var resources = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance;
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Saved observation";
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(InspectionChecklistServiceTests.Checklist() with
            { Items = InspectionChecklistServiceTests.Checklist().Items.Select(i => i with { Note = "Saved observation" }).ToArray() });
        await _vm.SaveAsync();
        Assert.That(_vm.SaveStatusText, Is.EqualTo(resources["Inspection_Saved"]));
        var reloadResponse = new TaskCompletionSource<InspectionChecklistDto>();
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns(reloadResponse.Task);

        var reload = _vm.ReloadAsync();
        Assert.That(_vm.IsSaveAcknowledged, Is.False);
        Assert.That(_vm.SaveStatusText, Is.EqualTo(resources["Inspection_Loading"]));
        reloadResponse.SetException(new HttpRequestException("Offline"));
        await reload;

        Assert.Multiple(() =>
        {
            Assert.That(_vm.Items[0].Note, Is.EqualTo("Saved observation"));
            Assert.That(_vm.HasUnsavedChanges, Is.False);
            Assert.That(_vm.HasError, Is.True);
            Assert.That(_vm.IsSaveAcknowledged, Is.False);
            Assert.That(_vm.SaveStatusText, Is.EqualTo(resources["Inspection_StatusError"]));
        });
    }

    [TestCase(false, HttpStatusCode.ServiceUnavailable, "Inspection_LoadError")]
    [TestCase(true, HttpStatusCode.ServiceUnavailable, "Inspection_SaveError")]
    [TestCase(true, HttpStatusCode.Conflict, "Inspection_Conflict")]
    [TestCase(false, HttpStatusCode.NotFound, "Inspection_NotFound")]
    [TestCase(false, HttpStatusCode.Forbidden, "Inspection_SignIn")]
    public async Task ErrorMessage_AfterCultureChange_RetranslatesAndNotifiesBindings(bool saving, HttpStatusCode status, string key)
    {
        var resources = RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance;
        var original = resources.CurrentCulture;
        try
        {
            resources.SetCulture(System.Globalization.CultureInfo.GetCultureInfo("en"));
            var exception = new HttpRequestException("Request failed", null, status);
            if (saving)
            {
                await _vm.ActivateAsync();
                _vm.Items[0].Note = "Keep this draft";
                _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                        It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>())).ThrowsAsync(exception);
                await _vm.SaveAsync();
            }
            else
            {
                _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(exception);
                await _vm.ActivateAsync();
            }
            var englishError = _vm.ErrorMessage;
            Assert.That(englishError, Is.EqualTo(resources[key]));
            var notifications = new List<string?>();
            _vm.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

            resources.SetCulture(System.Globalization.CultureInfo.GetCultureInfo("vi"));

            Assert.That(_vm.ErrorMessage, Is.EqualTo(resources[key]));
            Assert.That(_vm.ErrorMessage, Is.Not.EqualTo(englishError));
            Assert.That(notifications, Does.Contain(nameof(_vm.ErrorMessage)));
            Assert.That(_vm.SaveStatusText, Is.EqualTo("Chưa xác nhận tiến độ"));
            Assert.That(_vm.IsSaveAcknowledged, Is.False);
            if (saving) Assert.That(_vm.Items[0].Note, Is.EqualTo("Keep this draft"));
            _service.Verify(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Once);
            _service.Verify(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), saving ? Times.Once() : Times.Never());
        }
        finally { resources.SetCulture(original); }
    }

    [Test]
    public async Task AdditionalItem_ParticipatesInDynamicProgressAndDirtyItemSave()
    {
        var stored = InspectionChecklistServiceTests.Checklist() with
        { Items = [.. InspectionChecklistServiceTests.Checklist().Items, new("power_outlets", "Power outlets", false, null)] };
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => stored);
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<SaveInspectionChecklistItem> updates, (Guid UserId, long Epoch) _, CancellationToken _) =>
            {
                Assert.That(updates, Is.EqualTo(new[] { new SaveInspectionChecklistItem("power_outlets", true, "Both sockets work") }));
                return stored with { Items = stored.Items.Select(item => item.Code == "power_outlets"
                    ? item with { IsCompleted = true, Note = "Both sockets work" } : item).ToArray() };
            });

        await _vm.ActivateAsync();
        Assert.That(_vm.Progress, Is.EqualTo(.2));
        _vm.Items[^1].IsCompleted = true;
        _vm.Items[^1].Note = "Both sockets work";
        Assert.That(_vm.Progress, Is.EqualTo(.4));
        Assert.That(_vm.CanSave, Is.True);
        await _vm.SaveAsync();

        Assert.That(_vm.Progress, Is.EqualTo(.4));
        Assert.That(_vm.Items[^1].Note, Is.EqualTo("Both sockets work"));
        Assert.That(_vm.HasUnsavedChanges, Is.False);
        Assert.That(_vm.IsSaveAcknowledged, Is.True);
    }

    [Test]
    public async Task ConflictReload_CanceledThenReactivated_KeepsReloadAvailableAndRecovers()
    {
        await _vm.ActivateAsync();
        _vm.Items[0].Note = "Private draft after conflict";
        _service.Setup(s => s.SaveAsync("room-1", It.IsAny<IReadOnlyList<SaveInspectionChecklistItem>>(),
                It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Conflict", null, HttpStatusCode.Conflict));
        await _vm.SaveAsync();
        Assert.That(_vm.HasConflict, Is.True);
        var oldResponse = new TaskCompletionSource<InspectionChecklistDto>();
        CancellationToken reloadToken = default;
        _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
            .Returns((string _, (Guid UserId, long Epoch) _, CancellationToken token) =>
            { reloadToken = token; return oldResponse.Task; });
        var reload = _vm.ReloadAsync();
        try
        {
            Assert.That(_vm.IsLoading, Is.True);
            _vm.Deactivate();
            await _vm.ActivateAsync();

            Assert.Multiple(() =>
            {
                Assert.That(reloadToken.IsCancellationRequested, Is.True);
                Assert.That(_vm.IsLoading, Is.False);
                Assert.That(_vm.Items[0].Note, Is.EqualTo("Private draft after conflict"));
                Assert.That(_vm.HasUnsavedChanges, Is.True);
                Assert.That(_vm.HasConflict, Is.True);
                Assert.That(_vm.HasError, Is.True, "The error banner containing Reload must remain visible.");
                Assert.That(_vm.ErrorMessage, Is.EqualTo(RoomToRentRadar.Core.Localization.LocalizationResourceManager.Instance["Inspection_Conflict"]));
                Assert.That(_vm.CanSave, Is.False);
            });
            _service.Verify(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
            var fresh = InspectionChecklistServiceTests.Checklist() with
            { Items = InspectionChecklistServiceTests.Checklist().Items.Select(i => i with { Note = "Fresh server observation" }).ToArray() };
            _service.Setup(s => s.GetAsync("room-1", It.IsAny<(Guid UserId, long Epoch)>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(fresh);

            await _vm.ReloadAsync();

            Assert.That(_vm.HasConflict, Is.False);
            Assert.That(_vm.HasError, Is.False);
            Assert.That(_vm.ErrorMessage, Is.Null);
            Assert.That(_vm.HasUnsavedChanges, Is.False);
            Assert.That(_vm.Items[0].Note, Is.EqualTo("Fresh server observation"));
            _vm.Items[0].Note = "Updated after recovery";
            Assert.That(_vm.CanSave, Is.True);
            oldResponse.SetResult(InspectionChecklistServiceTests.Checklist());
            await reload;
            Assert.That(_vm.Items[0].Note, Is.EqualTo("Updated after recovery"));
            Assert.That(_vm.HasConflict, Is.False);
        }
        finally
        {
            oldResponse.TrySetCanceled();
            await reload;
        }
    }
}
