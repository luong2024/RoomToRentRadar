using System.Net;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Services;

[TestFixture]
public class FavouriteCoordinatorTests
{
    private IFavouriteGateway _gateway = null!;
    private IAppSession _appSession = null!;
    private IFavouriteFeedbackService _feedback = null!;
    private ControlledDelayProvider _delayProvider = null!;
    private FavouriteCoordinator _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<IFavouriteGateway>();
        _appSession = Substitute.For<IAppSession>();
        _appSession.CurrentRole.Returns("Student");
        _feedback = Substitute.For<IFavouriteFeedbackService>();
        _delayProvider = new ControlledDelayProvider();
        _sut = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback);
    }

    [TearDown]
    public void TearDown() => _sut.Dispose();

    [Test]
    public async Task ToggleFavouriteAsync_WhenGuest_ReturnsRequiresSignInWithoutCallingGateway()
    {
        _appSession.CurrentRole.Returns((string?)null);

        var outcome = await _sut.ToggleFavouriteAsync("room-1", "Room 1");

        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.RequiresSignIn));
        await _gateway.DidNotReceiveWithAnyArgs().AddFavouriteAsync(default!);
        await _gateway.DidNotReceiveWithAnyArgs().RemoveFavouriteAsync(default!);
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenAdding_SetsOptimisticAndCallsGateway()
    {
        var events = new List<FavouriteChangedEventArgs>();
        _sut.FavouriteChanged += (_, e) => events.Add(e);

        var outcome = await _sut.ToggleFavouriteAsync("room-1", "Room 1", currentKnownState: false);

        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.Added));
        Assert.That(_sut.IsFavourite("room-1"), Is.True);
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That(events[0].IsFavourite, Is.True);
        await _gateway.Received(1).AddFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenAddReturns409_RollsBackAndShowsLimitError()
    {
        _gateway.AddFavouriteAsync("room-201", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Limit reached", HttpStatusCode.Conflict, "FAVOURITE_LIMIT_EXCEEDED"));

        var outcome = await _sut.ToggleFavouriteAsync("room-201", "Room 201", currentKnownState: false);

        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.LimitExceeded));
        Assert.That(_sut.IsFavourite("room-201"), Is.False);
        await _feedback.Received(1).ShowErrorAsync("Fav_Error_LimitReached", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ToggleFavouriteAsync_WhenAddFails_RollsBackAndShowsSyncError()
    {
        _gateway.AddFavouriteAsync("room-1", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Network down"));

        var outcome = await _sut.ToggleFavouriteAsync("room-1", "Room 1", currentKnownState: false);

        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.Failed));
        Assert.That(_sut.IsFavourite("room-1"), Is.False);
        await _feedback.Received(1).ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RemoveWithUndoAsync_WhenUndoneWithin5Seconds_RestoresAndNeverCallsDelete()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);

        var outcome = await _sut.RemoveWithUndoAsync("room-1", "Room 1");

        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.PendingRemoval));
        Assert.That(_sut.IsFavourite("room-1"), Is.False);

        var undone = await _sut.UndoPendingRemovalAsync("room-1");

        Assert.That(undone, Is.True);
        Assert.That(_sut.IsFavourite("room-1"), Is.True);
        _delayProvider.CompleteAll();
        await Task.Yield();
        await _gateway.DidNotReceive().RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RemoveWithUndoAsync_When5SecondsElapse_CallsRemoveFavouriteAsync()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);

        await _sut.RemoveWithUndoAsync("room-1", "Room 1");
        _delayProvider.CompleteAll();
        await Task.Yield();

        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RemoveWithUndoAsync_WhenConsecutiveRemovalOccurs_FlushesPreviousImmediately()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);
        _sut.TrackRoomState("room-2", isFavourite: true);

        await _sut.RemoveWithUndoAsync("room-1", "Room 1");
        await _sut.RemoveWithUndoAsync("room-2", "Room 2");

        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().RemoveFavouriteAsync("room-2", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task FlushPendingRemovalsAsync_CommitsPendingDeleteImmediately()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);
        await _sut.RemoveWithUndoAsync("room-1", "Room 1");

        await _sut.FlushPendingRemovalsAsync();

        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OnRoleChanged_WhenGuestSignsIn_ResumesPendingAddFavourite()
    {
        _appSession.CurrentRole.Returns((string?)null);
        await _sut.ToggleFavouriteAsync("room-9", "Room 9");

        _appSession.CurrentRole.Returns("Student");
        _appSession.RoleChanged += Raise.Event();
        await Task.Yield();

        await _gateway.Received(1).AddFavouriteAsync("room-9", Arg.Any<CancellationToken>());
        Assert.That(_sut.IsFavourite("room-9"), Is.True);
    }

    [Test]
    public async Task RemoveWithUndoAsync_WhenCommitFailsAfter5Seconds_RestoresFavouriteAndShowsError()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);
        _gateway.RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Network error"));
        var errorShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _feedback.ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                errorShown.TrySetResult();
                return Task.CompletedTask;
            });

        await _sut.RemoveWithUndoAsync("room-1", "Room 1");
        _delayProvider.CompleteAll();
        await errorShown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(_sut.IsFavourite("room-1"), Is.True);
        await _feedback.Received(1).ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task FlushPendingRemovalsAsync_DismissesUndoSnackbarAndCommitsDelete()
    {
        _sut.TrackRoomState("room-1", isFavourite: true);
        await _sut.RemoveWithUndoAsync("room-1", "Room 1");

        await _sut.FlushPendingRemovalsAsync();

        await _feedback.Received(1).DismissUndoAsync(Arg.Any<CancellationToken>());
        await _gateway.Received(1).RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task TrackRoomState_WhenAddIsInFlight_DoesNotOverwritePendingAdd()
    {
        var addTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.AddFavouriteAsync("room-1", Arg.Any<CancellationToken>()).Returns(addTcs.Task);

        var toggleTask = _sut.ToggleFavouriteAsync("room-1", "Room 1", currentKnownState: false);
        _sut.TrackRoomState("room-1", isFavourite: false);

        Assert.That(_sut.IsFavourite("room-1"), Is.True);

        addTcs.SetResult();
        var outcome = await toggleTask;
        Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.Added));
        Assert.That(_sut.IsFavourite("room-1"), Is.True);
    }

    [Test]
    public async Task ClearPendingSignInRoom_WhenGuestCancelsLogin_DoesNotResumeOnLaterSignIn()
    {
        _appSession.CurrentRole.Returns((string?)null);
        await _sut.ToggleFavouriteAsync("room-9", "Room 9");

        _sut.ClearPendingSignInRoom();

        _appSession.CurrentRole.Returns("Student");
        _appSession.RoleChanged += Raise.Event();
        await Task.Yield();

        await _gateway.DidNotReceive().AddFavouriteAsync("room-9", Arg.Any<CancellationToken>());
        Assert.That(_sut.IsFavourite("room-9"), Is.False);
    }

    [Test]
    public async Task IsPendingRemoval_WhenDeleteIsInFlight_RemainsTrueAndBlocksReplaceFavouriteSet()
    {
        var deleteTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>()).Returns(deleteTcs.Task);
        _sut.TrackRoomState("room-1", isFavourite: true);

        await _sut.RemoveWithUndoAsync("room-1", "Room 1");
        var flushTask = _sut.FlushPendingRemovalsAsync();

        Assert.That(_sut.IsPendingRemoval("room-1"), Is.True);
        _sut.ReplaceFavouriteSet(["room-1"]);
        _sut.TrackRoomState("room-1", isFavourite: true);
        Assert.That(_sut.IsFavourite("room-1"), Is.False);

        deleteTcs.SetResult();
        await flushTask;

        Assert.That(_sut.IsPendingRemoval("room-1"), Is.False);
    }

    [Test] // T21 (add offline)
    public async Task ToggleFavouriteAsync_WhenNetworkErrorWithQueue_QueuesAddKeepsHeartAndShowsQueuedMessage()
    {
        var queue = Substitute.For<IPendingOperationQueue>();
        queue.EnqueueAddFavouriteAsync("room-1", Arg.Any<CancellationToken>()).Returns(true);
        queue.GetPendingStatesSnapshot().Returns(new Dictionary<string, PendingOperationKind>());
        var connectivity = Substitute.For<IConnectivity>();
        connectivity.IsOnline.Returns(true);
        _gateway.AddFavouriteAsync("room-1", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        using var sut = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback, queue, connectivity);

        var outcome = await sut.ToggleFavouriteAsync("room-1", "Room 1", currentKnownState: false);

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.QueuedOffline));
            Assert.That(sut.IsFavourite("room-1"), Is.True);
        });
        await queue.Received(1).EnqueueAddFavouriteAsync("room-1", Arg.Any<CancellationToken>());
        await _feedback.Received(1).ShowInfoAsync("Fav_Queued_Offline", Arg.Any<CancellationToken>());
        await _feedback.DidNotReceiveWithAnyArgs().ShowErrorAsync(default!, default);
    }

    [Test] // T21 (remove after 5s offline + 500 regression)
    public async Task RemoveWithUndoAsync_WhenOfflineAfter5Seconds_QueuesRemoveAndKeepsHeartOff_While500Restores()
    {
        var queue = Substitute.For<IPendingOperationQueue>();
        queue.EnqueueRemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>()).Returns(true);
        queue.GetPendingStatesSnapshot().Returns(new Dictionary<string, PendingOperationKind>());
        var connectivity = Substitute.For<IConnectivity>();
        connectivity.IsOnline.Returns(false);

        var infoShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _feedback.ShowInfoAsync("Fav_Queued_Offline_Removed", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                infoShown.TrySetResult();
                return Task.CompletedTask;
            });

        using var sut = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback, queue, connectivity);
        sut.TrackRoomState("room-1", isFavourite: true);

        await sut.RemoveWithUndoAsync("room-1", "Room 1");
        _delayProvider.CompleteAll();
        await infoShown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(sut.IsFavourite("room-1"), Is.False);
        await queue.Received(1).EnqueueRemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
        await _gateway.DidNotReceive().RemoveFavouriteAsync("room-1", Arg.Any<CancellationToken>());
        await _feedback.Received(1).ShowInfoAsync("Fav_Queued_Offline_Removed", Arg.Any<CancellationToken>());
        await _feedback.DidNotReceive().ShowInfoAsync("Fav_Queued_Offline", Arg.Any<CancellationToken>());
        await _feedback.DidNotReceiveWithAnyArgs().ShowErrorAsync(default!, default);

        // Server 500 still restores heart and shows sync error even when queue is present.
        connectivity.IsOnline.Returns(true);
        _gateway.AddFavouriteAsync("room-500", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Server error", HttpStatusCode.InternalServerError));

        var errOutcome = await sut.ToggleFavouriteAsync("room-500", "Room 500", currentKnownState: false);
        Assert.That(errOutcome, Is.EqualTo(FavouriteToggleOutcome.Failed));
        Assert.That(sut.IsFavourite("room-500"), Is.False);
        await _feedback.Received(1).ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>());
    }

    [Test] // T28
    public async Task OfflineEnqueueFailure_RollsBackAddAndRestoresRemove_WithoutQueuedMessage()
    {
        var queue = Substitute.For<IPendingOperationQueue>();
        queue.EnqueueAddFavouriteAsync("room-add", Arg.Any<CancellationToken>()).Returns(false);
        queue.EnqueueRemoveFavouriteAsync("room-del", Arg.Any<CancellationToken>()).Returns(false);
        queue.GetPendingStatesSnapshot().Returns(new Dictionary<string, PendingOperationKind>());
        var connectivity = Substitute.For<IConnectivity>();
        connectivity.IsOnline.Returns(false);

        using var sut = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback, queue, connectivity);
        sut.TrackRoomState("room-del", isFavourite: true);

        var removeErrorShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errorCalls = 0;
        _feedback.ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (Interlocked.Increment(ref errorCalls) >= 2)
                {
                    removeErrorShown.TrySetResult();
                }

                return Task.CompletedTask;
            });

        var addOutcome = await sut.ToggleFavouriteAsync("room-add", "Room Add", currentKnownState: false);
        Assert.Multiple(() =>
        {
            Assert.That(addOutcome, Is.EqualTo(FavouriteToggleOutcome.Failed));
            Assert.That(sut.IsFavourite("room-add"), Is.False);
        });

        await sut.RemoveWithUndoAsync("room-del", "Room Del");
        _delayProvider.CompleteAll();
        await removeErrorShown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(sut.IsFavourite("room-del"), Is.True);
        await _feedback.DidNotReceive().ShowInfoAsync("Fav_Queued_Offline", Arg.Any<CancellationToken>());
        await _feedback.Received(2).ShowErrorAsync("Fav_Error_SyncFailed", Arg.Any<CancellationToken>());
    }

    [Test]
    public void ReplaceFavouriteSet_AndTrackRoomState_OverlayPendingOperationsAndHandleDroppedReplayEvents()
    {
        var pendingState = new Dictionary<string, PendingOperationKind>
        {
            ["room-removed"] = PendingOperationKind.RemoveFavourite,
            ["room-added"] = PendingOperationKind.AddFavourite
        };
        var queue = Substitute.For<IPendingOperationQueue>();
        queue.GetPendingStatesSnapshot().Returns(_ => new Dictionary<string, PendingOperationKind>(pendingState));
        var replayer = Substitute.For<IPendingOperationReplayer>();

        using var sut = new FavouriteCoordinator(_gateway, _appSession, _delayProvider, _feedback, queue, replayer: replayer);

        sut.ReplaceFavouriteSet(["room-removed", "room-kept"]);
        sut.TrackRoomState("room-added", isFavourite: false);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsFavourite("room-removed"), Is.False);
            Assert.That(sut.IsFavourite("room-kept"), Is.True);
            Assert.That(sut.IsFavourite("room-added"), Is.True);
        });

        // Replayer removes the row before raising OperationDropped; 409 reverts room-added and shows limit reached.
        pendingState.Remove("room-added");
        replayer.OperationDropped += Raise.EventWith(
            replayer,
            new PendingOperationDroppedEventArgs(
                new PendingOperation("op1", PendingOperationKind.AddFavourite, "room-added", "k1", DateTimeOffset.UtcNow, 0),
                HttpStatusCode.Conflict,
                "Fav_Error_LimitReached"));

        Assert.That(sut.IsFavourite("room-added"), Is.False);
        _feedback.Received(1).ShowErrorAsync("Fav_Error_LimitReached", Arg.Any<CancellationToken>());

        // Dropped 404 reverts heart to false as well.
        sut.TrackRoomState("room-404", isFavourite: true);
        replayer.OperationDropped += Raise.EventWith(
            replayer,
            new PendingOperationDroppedEventArgs(
                new PendingOperation("op2", PendingOperationKind.AddFavourite, "room-404", "k2", DateTimeOffset.UtcNow, 0),
                HttpStatusCode.NotFound,
                null));

        Assert.That(sut.IsFavourite("room-404"), Is.False);
    }

    private sealed class ControlledDelayProvider : IDelayProvider
    {
        private readonly List<TaskCompletionSource> _pending = [];

        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            lock (_pending)
            {
                _pending.Add(tcs);
            }

            return tcs.Task;
        }

        public void CompleteAll()
        {
            List<TaskCompletionSource> copy;
            lock (_pending)
            {
                copy = [.. _pending];
                _pending.Clear();
            }

            foreach (var tcs in copy)
            {
                tcs.TrySetResult();
            }
        }
    }
}
