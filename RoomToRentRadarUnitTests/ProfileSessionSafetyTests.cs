using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Profile;
using RoomToRentRadar.Services.Profile;
using RoomToRentRadar.ViewModels.Profile;
using RoomToRentRadar.Infrastructure.Api;
using Moq;
using System.Globalization;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class ProfileSessionSafetyTests
{
    [Test]
    public async Task CurrentUserChanged_ClearsSavedIdentityPreviewsBeforeLoadingNewUser()
    {
        var userA = new AuthUser(Guid.NewGuid(), "a@example.com", "LANDLORD", "LOCAL", true);
        var userB = new AuthUser(Guid.NewGuid(), "b@example.com", "LANDLORD", "LOCAL", true);
        var session = new FakeSession(userA);
        var profiles = new SwitchingProfileService(new ProfileApiDto
        {
            UserId = userA.Id, Role = "LANDLORD", FullName = "A",
            Landlord = new LandlordProfileDto { CitizenIdNumber = "********1234", IdentityFrontPhotoUrl = "https://example.com/front?sig=abc" }
        });
        var vm = new ProfileViewModel(profiles, new NoOpErrorHandler(), session, new RecordingDispatcher());
        await vm.LoadAsync();
        Assert.That(vm.HasSavedIdentityFront, Is.True);
        await session.SaveSessionAsync("access", "refresh", userB);
        Assert.Multiple(() =>
        {
            Assert.That(vm.HasSavedIdentityFront, Is.False);
            Assert.That(vm.SavedIdentityFrontPreview, Is.Null);
            Assert.That(vm.SavedCitizenIdNumber, Is.Null);
        });
        profiles.CompleteNewProfile(new ProfileApiDto { UserId = userB.Id, Role = "LANDLORD", FullName = "B" });
    }
    [Test]
    public async Task SavedIdentityDocuments_AreDisplayedSeparatelyAndNeverResubmittedAsDraft()
    {
        var user = new AuthUser(Guid.NewGuid(), "landlord@example.com", "LANDLORD", "LOCAL", true);
        var response = new ProfileApiDto
        {
            UserId = user.Id, Role = "LANDLORD", FullName = "Landlord",
            Landlord = new LandlordProfileDto
            {
                CitizenIdNumber = "********9999", IdentityFrontPhotoUrl = "https://example.com/front?sig=front",
                IdentityBackPhotoUrl = "https://example.com/back?sig=back"
            }
        };
        var service = new Mock<IProfileService>();
        service.Setup(x => x.GetMyProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync(response);
        service.Setup(x => x.UpdateAsync(It.IsAny<ProfileApiDto>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        var vm = new ProfileViewModel(service.Object, new NoOpErrorHandler(), new FakeSession(user), new RecordingDispatcher());
        await vm.LoadAsync();
        Assert.Multiple(() =>
        {
            Assert.That(vm.SavedCitizenIdNumber, Is.EqualTo("********9999"));
            Assert.That(vm.HasSavedIdentityFront, Is.True);
            Assert.That(vm.HasSavedIdentityBack, Is.True);
            Assert.That(((Microsoft.Maui.Controls.UriImageSource)vm.SavedIdentityFrontPreview!).CachingEnabled, Is.False);
            Assert.That(vm.CitizenIdNumber, Is.Null);
        });
        vm.SetKycDocument(true, [1], "image/jpeg");
        vm.DiscardKycDraftCommand.Execute(null);
        Assert.That(vm.HasSavedIdentityFront, Is.True);
        await vm.SaveAsync();
        service.Verify(x => x.UpdateAsync(It.Is<ProfileApiDto>(p => p.Landlord!.CitizenIdNumber == null && p.Landlord.IdentityFrontDocument == null && p.Landlord.IdentityBackDocument == null), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(vm.HasSavedIdentityBack, Is.True);
    }
    [Test]
    public async Task CancelLoading_CancelsRequestAndDoesNotApplyLateResponse()
    {
        var user = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var response = new TaskCompletionSource<ProfileApiDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IProfileService>();
        CancellationToken token = default;
        service.Setup(x => x.GetMyProfileAsync(It.IsAny<CancellationToken>())).Callback<CancellationToken>(t => token = t).Returns(response.Task);
        var vm = new ProfileViewModel(service.Object, new NoOpErrorHandler(), new FakeSession(user), new RecordingDispatcher());
        var loading = vm.LoadAsync();
        Assert.That(vm.IsLoading, Is.True);
        vm.CancelLoadingCommand.Execute(null);
        Assert.That(token.IsCancellationRequested, Is.True);
        response.SetResult(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Late" });
        await loading;
        Assert.Multiple(() => { Assert.That(vm.IsLoading, Is.False); Assert.That(vm.FullName, Is.Empty); });
    }

    [TestCase("empty", 1)]
    [TestCase("partial", 0)]
    [TestCase("complete", 1)]
    public async Task SaveAsync_LandlordKyc_OnlyBlocksIncompleteDraft(string state, int expectedCalls)
    {
        var user = new AuthUser(Guid.NewGuid(), "landlord@example.com", "LANDLORD", "LOCAL", true);
        var response = new ProfileApiDto { UserId = user.Id, Role = "LANDLORD", FullName = "Landlord" };
        var service = new Mock<IProfileService>();
        service.Setup(x => x.GetMyProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync(response);
        service.Setup(x => x.UpdateAsync(It.IsAny<ProfileApiDto>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        var viewModel = new ProfileViewModel(service.Object, new NoOpErrorHandler(), new FakeSession(user), new RecordingDispatcher());
        await viewModel.LoadAsync();
        if (state != "empty") viewModel.CitizenIdNumber = "001202009999";
        if (state == "complete")
        {
            viewModel.CitizenIdIssueDate = new DateTime(2021, 6, 15);
            viewModel.SetKycDocument(true, [1], "image/jpeg");
            viewModel.SetKycDocument(false, [2], "image/png");
        }

        await viewModel.SaveAsync();

        service.Verify(x => x.UpdateAsync(It.IsAny<ProfileApiDto>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Exactly(expectedCalls));
        if (state == "complete")
            service.Verify(x => x.UpdateAsync(It.Is<ProfileApiDto>(p => p.Landlord!.CitizenIdNumber == "001202009999" && p.Landlord.IdentityFrontDocument != null && p.Landlord.IdentityBackDocument != null && p.Landlord.CitizenIdIssueDate == new DateOnly(2021, 6, 15)), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task DiscardKycDraft_ClearsKycAndAllowsProfileSave()
    {
        var user = new AuthUser(Guid.NewGuid(), "landlord@example.com", "LANDLORD", "LOCAL", true);
        var response = new ProfileApiDto { UserId = user.Id, Role = "LANDLORD", FullName = "Landlord" };
        var service = new Mock<IProfileService>();
        service.Setup(x => x.GetMyProfileAsync(It.IsAny<CancellationToken>())).ReturnsAsync(response);
        service.Setup(x => x.UpdateAsync(It.IsAny<ProfileApiDto>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        var viewModel = new ProfileViewModel(service.Object, new NoOpErrorHandler(), new FakeSession(user), new RecordingDispatcher());
        await viewModel.LoadAsync();
        viewModel.CitizenIdNumber = "001202009999";
        viewModel.SetKycDocument(true, [1], "image/jpeg");
        viewModel.SetKycDocument(false, [2], "image/png");
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IdentityFrontPreview, Is.Not.Null);
            Assert.That(viewModel.IdentityBackPreview, Is.Not.Null);
        });
        viewModel.DiscardKycDraftCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IdentityFrontPreview, Is.Null);
            Assert.That(viewModel.IdentityBackPreview, Is.Null);
        });
        await viewModel.SaveAsync();
        service.Verify(x => x.UpdateAsync(It.Is<ProfileApiDto>(p => p.Landlord!.CitizenIdNumber == null && p.Landlord.IdentityFrontDocument == null), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void ProfileFallbacks_WhenLanguageChanges_RefreshDisplayedValues()
    {
        var resources = LocalizationResourceManager.Instance;
        var originalCulture = resources.CurrentCulture;
        try
        {
            resources.SetCulture(CultureInfo.GetCultureInfo("en"));
            var user = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
            var viewModel = new ProfileViewModel(new StaticProfileService(new ProfileApiDto()),
                new NoOpErrorHandler(), new FakeSession(user));
            viewModel.Role = "STUDENT";
            var changed = new List<string?>();
            viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            resources.SetCulture(CultureInfo.GetCultureInfo("vi"));

            Assert.That(viewModel.FullNameDisplay, Is.EqualTo("Chưa cung cấp họ tên"));
            Assert.That(viewModel.VerificationStatusDisplay, Is.EqualTo("Chưa gửi xác minh"));
            Assert.That(viewModel.RoleDisplay, Is.EqualTo("Sinh viên"));
            Assert.That(changed, Does.Contain(nameof(ProfileViewModel.FullNameDisplay)));
            Assert.That(changed, Does.Contain(nameof(ProfileViewModel.VerificationStatusDisplay)));
            Assert.That(changed, Does.Contain(nameof(ProfileViewModel.RoleDisplay)));
        }
        finally
        {
            resources.SetCulture(originalCulture);
        }
    }

    [Test]
    public async Task ChooseAvatarAsync_WhenPickerIsCancelled_LeavesProfileUnchanged()
    {
        var user = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var picker = new Mock<IProfileAvatarPicker>();
        picker.Setup(p => p.PickAsync()).ReturnsAsync((Microsoft.Maui.Storage.FileResult?)null);
        var viewModel = new ProfileViewModel(
            new StaticProfileService(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "User A" }),
            new NoOpErrorHandler(), new FakeSession(user), new RecordingDispatcher(), picker.Object);
        await viewModel.LoadAsync();

        await viewModel.ChooseAvatarAsync();

        Assert.That(viewModel.IsDirty, Is.False);
        picker.Verify(p => p.PickAsync(), Times.Once);
    }

    [Test]
    public async Task ChooseAvatarAsync_WhenUserSignsOutDuringPicker_DiscardsSelection()
    {
        var user = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var session = new FakeSession(user);
        var selection = new TaskCompletionSource<Microsoft.Maui.Storage.FileResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = new Mock<IProfileAvatarPicker>();
        picker.Setup(p => p.PickAsync()).Returns(selection.Task);
        var viewModel = new ProfileViewModel(
            new StaticProfileService(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "User A" }),
            new NoOpErrorHandler(), session, new RecordingDispatcher(), picker.Object);
        await viewModel.LoadAsync();
        var picking = viewModel.ChooseAvatarAsync();
        await session.ClearSessionAsync();
        selection.SetResult(null);

        await picking;

        Assert.That(viewModel.StatusMessage, Is.EqualTo("The account changed while choosing an avatar. The selection was discarded."));
        Assert.That(viewModel.AvatarPreview, Is.Null);
    }

    [Test]
    public void CanApplyProfile_WhenSessionChangedAfterRequest_ReturnsFalse()
    {
        var originalUser = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var nextUser = new AuthUser(Guid.NewGuid(), "b@example.com", "STUDENT", "LOCAL", true);
        var session = new FakeSession(nextUser);
        var profile = new ProfileApiDto { UserId = originalUser.Id, Role = "STUDENT" };

        var canApply = ProfileSessionGuard.CanApplyProfile(session, originalUser, profile);

        Assert.That(canApply, Is.False);
    }

    [Test]
    public void TryDecode_WhenPersistedAvatarDataUri_ReturnsOriginalBytes()
    {
        var original = new byte[] { 1, 2, 3, 4 };
        var dataUri = $"data:image/png;base64,{Convert.ToBase64String(original)}";

        var decoded = AvatarDataUri.TryDecode(dataUri, out var bytes);

        Assert.Multiple(() =>
        {
            Assert.That(decoded, Is.True);
            Assert.That(bytes, Is.EqualTo(original));
        });
    }

    [Test]
    public async Task UpdateAsync_WhenPendingAvatarBelongsToPreviousUser_DoesNotSendItForCurrentUser()
    {
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var pendingAvatar = new PendingProfileAvatar();
        pendingAvatar.Set(userA, "data:image/png;base64,YXZhdGFyLWZvci11c2VyLWE=");
        var client = new CapturingApiClient();
        var service = new ProfileService(client);
        var profile = new ProfileApiDto { Role = "STUDENT", FullName = "User B" };

        await service.UpdateAsync(profile, pendingAvatar.GetFor(userB));

        Assert.Multiple(() =>
        {
            Assert.That(((UpdateTenantProfileRequest)client.PutRequest!).AvatarUrl, Is.Null);
            Assert.That(pendingAvatar.GetFor(userA), Is.Null);
        });
    }

    [Test]
    public async Task CurrentUserChanged_WhenProfilePageIsShowingAnotherAccount_ClearsOldProfileThenLoadsNewAccount()
    {
        var userA = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var userB = new AuthUser(Guid.NewGuid(), "b@example.com", "STUDENT", "LOCAL", true);
        var session = new FakeSession(userA);
        var profiles = new SwitchingProfileService(
            new ProfileApiDto { UserId = userA.Id, Role = "STUDENT", FullName = "User A" });
        var viewModel = new ProfileViewModel(profiles, new NoOpErrorHandler(), session, new RecordingDispatcher());

        await viewModel.LoadAsync();
        Assert.That(viewModel.FullName, Is.EqualTo("User A"));

        await session.SaveSessionAsync("access", "refresh", userB);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.FullName, Is.Empty, "Old profile data must disappear before the new request completes.");
            Assert.That(viewModel.AccountEmail, Is.EqualTo("b@example.com"), "Only the current session identity may be shown while reload is pending.");
            Assert.That(viewModel.AvatarUrl, Is.Null);
        });

        profiles.CompleteNewProfile(new ProfileApiDto { UserId = userB.Id, Role = "STUDENT", FullName = "User B" });

        for (var attempt = 0; attempt < 20 && viewModel.FullName != "User B"; attempt++)
        {
            await Task.Delay(10);
        }

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.FullName, Is.EqualTo("User B"));
            Assert.That(viewModel.AccountEmail, Is.EqualTo("b@example.com"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenEarlierRequestFinishesAfterLaterRequest_DoesNotOverwriteNewerProfile()
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.com", "STUDENT", "LOCAL", true);
        var profiles = new QueuedProfileService();
        var viewModel = new ProfileViewModel(profiles, new NoOpErrorHandler(), new FakeSession(user));

        var firstLoad = viewModel.LoadAsync();
        await profiles.FirstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var secondLoad = viewModel.LoadAsync();
        await profiles.SecondRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        profiles.CompleteSecond(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Newest profile" });
        await secondLoad;
        profiles.CompleteFirst(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Stale profile" });
        await firstLoad;

        Assert.That(viewModel.FullName, Is.EqualTo("Newest profile"));
    }

    [Test]
    public async Task CurrentUserChanged_WhenRaisedFromBackgroundThread_DispatchesProfileStateUpdate()
    {
        var userA = new AuthUser(Guid.NewGuid(), "a@example.com", "STUDENT", "LOCAL", true);
        var userB = new AuthUser(Guid.NewGuid(), "b@example.com", "STUDENT", "LOCAL", true);
        var session = new FakeSession(userA);
        var profiles = new SwitchingProfileService(new ProfileApiDto { UserId = userA.Id, Role = "STUDENT", FullName = "User A" });
        var dispatcher = new RecordingDispatcher();
        var viewModel = new ProfileViewModel(profiles, new NoOpErrorHandler(), session, dispatcher);

        await viewModel.LoadAsync();
        await Task.Run(() => session.SaveSessionAsync("access", "refresh", userB));

        Assert.Multiple(() =>
        {
            Assert.That(dispatcher.DispatchCount, Is.EqualTo(1));
            Assert.That(viewModel.FullName, Is.Empty);
            Assert.That(viewModel.AccountEmail, Is.EqualTo("b@example.com"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenSameUserHasPendingAvatar_RestoresPendingAvatarPreview()
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.com", "STUDENT", "LOCAL", true);
        var pendingAvatar = new PendingProfileAvatar();
        var profiles = new StaticProfileService(new ProfileApiDto
        {
            UserId = user.Id,
            Role = "STUDENT",
            FullName = "Profile user",
            AvatarUrl = "https://cdn.example/avatar.png"
        });
        var viewModel = new ProfileViewModel(
            profiles,
            new NoOpErrorHandler(),
            new FakeSession(user),
            new RecordingDispatcher(),
            pendingAvatar);

        await viewModel.LoadAsync();
        pendingAvatar.Set(user.Id, "data:image/png;base64,AQIDBA==");
        await viewModel.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.AvatarUrl, Is.EqualTo("https://cdn.example/avatar.png"));
            Assert.That(viewModel.AvatarPreview, Is.Not.Null);
        });
    }

    [Test]
    public async Task SaveAsync_WhenEarlierLoadCompletesAfterSave_DoesNotOverwriteSavedProfile()
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.com", "STUDENT", "LOCAL", true);
        var profiles = new InterleavedProfileService(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Initial profile" });
        var viewModel = new ProfileViewModel(profiles, new NoOpErrorHandler(), new FakeSession(user));

        await viewModel.LoadAsync();
        var staleLoad = viewModel.LoadAsync();
        await profiles.LoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        viewModel.FullName = "Saved profile";
        var save = viewModel.SaveAsync();
        await profiles.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        profiles.CompleteSave(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Saved profile" });
        await save;
        profiles.CompleteLoad(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Stale profile" });
        await staleLoad;

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.FullName, Is.EqualTo("Saved profile"));
            Assert.That(viewModel.StatusMessage, Is.EqualTo("Profile saved successfully."));
        });
    }

    [Test]
    public async Task ShouldLoadOnAppearing_WhenProfileHasUnsavedEdits_ReturnsFalse()
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.com", "STUDENT", "LOCAL", true);
        var viewModel = new ProfileViewModel(
            new StaticProfileService(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Initial profile" }),
            new NoOpErrorHandler(),
            new FakeSession(user));

        await viewModel.LoadAsync();
        viewModel.FullName = "Unsaved profile";

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsDirty, Is.True);
            Assert.That(viewModel.ShouldLoadOnAppearing, Is.False);
        });
    }

    [Test]
    public async Task SaveAsync_WhenCalledTwiceBeforeFirstResponse_SendsOnlyOneUpdate()
    {
        var user = new AuthUser(Guid.NewGuid(), "user@example.com", "STUDENT", "LOCAL", true);
        var profiles = new InterleavedProfileService(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Initial profile" });
        var viewModel = new ProfileViewModel(profiles, new NoOpErrorHandler(), new FakeSession(user));

        await viewModel.LoadAsync();
        viewModel.FullName = "Saved profile";
        var firstSave = viewModel.SaveAsync();
        await profiles.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var secondSave = viewModel.SaveAsync();

        Assert.That(profiles.UpdateCallCount, Is.EqualTo(1));

        profiles.CompleteSave(new ProfileApiDto { UserId = user.Id, Role = "STUDENT", FullName = "Saved profile" });
        await Task.WhenAll(firstSave, secondSave);
        Assert.That(viewModel.FullName, Is.EqualTo("Saved profile"));
    }

    private sealed class CapturingApiClient : IApiClient
    {
        public object? PutRequest { get; private set; }

        public Task<TResponse?> GetAsync<TResponse>(string endpoint, CancellationToken cancellationToken = default) =>
            Task.FromResult<TResponse?>(default);

        public Task<TResponse?> PutAsync<TRequest, TResponse>(string endpoint, TRequest request, CancellationToken cancellationToken = default)
        {
            PutRequest = request;
            return Task.FromResult<TResponse?>(default);
        }
    }

    private sealed class FakeSession(AuthUser? user) : IAuthenticationSessionService
    {
        public bool IsAuthenticated => CurrentUser is not null;
        public bool IsInitialized => true;
        public AuthUser? CurrentUser { get; private set; } = user;
        public event EventHandler<AuthUser?>? CurrentUserChanged;
        public Task SaveSessionAsync(string accessToken, string refreshToken, AuthUser user, CancellationToken cancellationToken = default)
        {
            CurrentUser = user;
            CurrentUserChanged?.Invoke(this, user);
            return Task.CompletedTask;
        }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<string?> GetRefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsAuthenticated);
        public Task<bool> RefreshTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public async Task<LogoutResult> LogoutAsync(CancellationToken cancellationToken = default)
        {
            await ClearSessionAsync(cancellationToken);
            return new LogoutResult(LocalSessionCleared: true, ServerRevoked: true);
        }
        public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ClearSessionAsync(CancellationToken cancellationToken = default)
        {
            CurrentUser = null;
            CurrentUserChanged?.Invoke(this, null);
            return Task.CompletedTask;
        }
    }

    private sealed class NoOpErrorHandler : IErrorHandler
    {
        public void HandleError(Exception ex) { }
    }

    private sealed class RecordingDispatcher : IProfileUiThreadDispatcher
    {
        public int DispatchCount { get; private set; }

        public void Dispatch(Action action)
        {
            DispatchCount++;
            action();
        }
    }

    private sealed class StaticProfileService(ProfileApiDto profile) : IProfileService
    {
        public Task<ProfileApiDto?> GetMyProfileAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ProfileApiDto?>(profile);

        public Task<ProfileApiDto?> UpdateAsync(ProfileApiDto updatedProfile, string? newAvatarData, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProfileApiDto?>(updatedProfile);
    }

    private sealed class QueuedProfileService : IProfileService
    {
        private readonly TaskCompletionSource<ProfileApiDto?> _firstProfile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<ProfileApiDto?> _secondProfile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _requestCount;

        public TaskCompletionSource<bool> FirstRequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SecondRequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ProfileApiDto?> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            return Interlocked.Increment(ref _requestCount) switch
            {
                1 => Start(FirstRequestStarted, _firstProfile),
                2 => Start(SecondRequestStarted, _secondProfile),
                _ => throw new InvalidOperationException("Unexpected profile request.")
            };
        }

        public Task<ProfileApiDto?> UpdateAsync(ProfileApiDto profile, string? newAvatarData, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProfileApiDto?>(profile);

        public void CompleteFirst(ProfileApiDto profile) => _firstProfile.SetResult(profile);
        public void CompleteSecond(ProfileApiDto profile) => _secondProfile.SetResult(profile);

        private static Task<ProfileApiDto?> Start(TaskCompletionSource<bool> started, TaskCompletionSource<ProfileApiDto?> response)
        {
            started.SetResult(true);
            return response.Task;
        }
    }

    private sealed class InterleavedProfileService(ProfileApiDto initialProfile) : IProfileService
    {
        private readonly TaskCompletionSource<ProfileApiDto?> _pendingLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<ProfileApiDto?> _pendingSave = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _getCallCount;

        public TaskCompletionSource<bool> LoadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int UpdateCallCount { get; private set; }

        public Task<ProfileApiDto?> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _getCallCount) == 1)
            {
                return Task.FromResult<ProfileApiDto?>(initialProfile);
            }

            LoadStarted.TrySetResult(true);
            return _pendingLoad.Task;
        }

        public Task<ProfileApiDto?> UpdateAsync(ProfileApiDto profile, string? newAvatarData, CancellationToken cancellationToken = default)
        {
            UpdateCallCount++;
            SaveStarted.TrySetResult(true);
            return _pendingSave.Task;
        }

        public void CompleteLoad(ProfileApiDto profile) => _pendingLoad.SetResult(profile);
        public void CompleteSave(ProfileApiDto profile) => _pendingSave.SetResult(profile);
    }

    private sealed class SwitchingProfileService(ProfileApiDto firstProfile) : IProfileService
    {
        private readonly TaskCompletionSource<ProfileApiDto?> _nextProfile = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _getCallCount;
        public Task<ProfileApiDto?> GetMyProfileAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _getCallCount) == 1)
            {
                return Task.FromResult<ProfileApiDto?>(firstProfile);
            }

            return _nextProfile.Task;
        }

        public async Task<ProfileApiDto?> UpdateAsync(ProfileApiDto profile, string? newAvatarData, CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            return profile;
        }

        public void CompleteNewProfile(ProfileApiDto profile)
        {
            _nextProfile.SetResult(profile);
        }
    }
}
