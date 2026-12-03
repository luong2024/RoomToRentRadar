using System.Globalization;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;

namespace RoomToRentRadarUnitTests.Services;

/// <summary>
/// US10 AC1 / BR-CPR-01 / UC-13 A1 tests for <see cref="CompareTrayService"/>
/// and <see cref="CompareTrayInteractionHelper"/>.
/// </summary>
[TestFixture]
public class CompareTrayServiceTests
{
    private InMemoryCompareTrayStore _store = null!;
    private DateTime _now;
    private CompareTrayService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        AppResources.Culture = CultureInfo.GetCultureInfo("en-US");
        _store = new InMemoryCompareTrayStore();
        _now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        _sut = new CompareTrayService(_store, () =>
        {
            var current = _now;
            _now = _now.AddMinutes(1);
            return current;
        });
    }

    [TearDown]
    public void TearDown() => AppResources.Culture = CultureInfo.GetCultureInfo("en-US");

    [Test]
    public async Task ToggleAsync_UpToThreeRooms_PersistsAndRaisesChanged()
    {
        var changedCount = 0;
        _sut.Changed += (_, _) => changedCount++;

        var r1 = await _sut.ToggleAsync("r1", "Room 1");
        var r2 = await _sut.ToggleAsync("r2", "Room 2");
        var r3 = await _sut.ToggleAsync("r3", "Room 3");

        Assert.Multiple(() =>
        {
            Assert.That(r1.Outcome, Is.EqualTo(CompareAddOutcome.Added));
            Assert.That(r2.Outcome, Is.EqualTo(CompareAddOutcome.Added));
            Assert.That(r3.Outcome, Is.EqualTo(CompareAddOutcome.Added));
            Assert.That(_sut.Count, Is.EqualTo(3));
            Assert.That(_sut.IsFull, Is.True);
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r2", "r3" }));
            Assert.That(_store.SavedItems.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r2", "r3" }));
            Assert.That(changedCount, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ToggleAsync_FourthRoomWhenFull_ReturnsTrayFullWithoutMutating()
    {
        await _sut.ToggleAsync("r1", "Room 1");
        await _sut.ToggleAsync("r2", "Room 2");
        await _sut.ToggleAsync("r3", "Room 3");
        var changedCount = 0;
        _sut.Changed += (_, _) => changedCount++;

        var r4 = await _sut.ToggleAsync("r4", "Room 4");

        Assert.Multiple(() =>
        {
            Assert.That(r4.Outcome, Is.EqualTo(CompareAddOutcome.TrayFull));
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r2", "r3" }));
            Assert.That(changedCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task ToggleAsync_ExistingRoom_RemovesIt()
    {
        await _sut.ToggleAsync("r1", "Room 1");
        await _sut.ToggleAsync("r2", "Room 2");

        var toggled = await _sut.ToggleAsync("r1", "Room 1");

        Assert.Multiple(() =>
        {
            Assert.That(toggled.Outcome, Is.EqualTo(CompareAddOutcome.Removed));
            Assert.That(_sut.Contains("r1"), Is.False);
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r2" }));
        });
    }

    [Test]
    public async Task ReplaceAsync_ReplacesSelectedSlotInPlaceAndPersists()
    {
        await _sut.ToggleAsync("r1", "Room 1");
        await _sut.ToggleAsync("r2", "Room 2");
        await _sut.ToggleAsync("r3", "Room 3");

        var replaced = await _sut.ReplaceAsync("r2", "r4", "Room 4");

        Assert.Multiple(() =>
        {
            Assert.That(replaced.Outcome, Is.EqualTo(CompareAddOutcome.Replaced));
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r4", "r3" }));
            Assert.That(_store.SavedItems.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r4", "r3" }));
        });
    }

    [Test]
    public async Task EnsureLoadedAsync_RestoresPersistedItemsAcrossInstances()
    {
        await _sut.ToggleAsync("r1", "Room A");
        await _sut.ToggleAsync("r2", "Room B");

        var secondInstance = new CompareTrayService(_store);
        await secondInstance.EnsureLoadedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(secondInstance.Count, Is.EqualTo(2));
            Assert.That(secondInstance.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r2" }));
            Assert.That(secondInstance.Items[0].Title, Is.EqualTo("Room A"));
        });
    }

    [Test]
    public async Task ToggleWithReplacePromptAsync_WhenFullAndUserPicksSlot_ReplacesRoomAndShowsToast()
    {
        await _sut.ToggleAsync("r1", "Alpha Room");
        await _sut.ToggleAsync("r2", "Beta Room");
        await _sut.ToggleAsync("r3", "Gamma Room");

        var deviceActions = Substitute.For<IDeviceActions>();
        deviceActions.DisplayActionSheetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string[]>())
            .Returns("Beta Room");

        var outcome = await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            _sut, deviceActions, "r4", "Delta Room");

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(CompareAddOutcome.Replaced));
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r4", "r3" }));
        });
        await deviceActions.Received(1).DisplayToastAsync(Arg.Is<string>(msg => msg.Contains("3/3")));
    }

    [Test]
    public async Task ToggleWithReplacePromptAsync_WhenFullAndUserCancels_LeavesTrayUnchanged()
    {
        await _sut.ToggleAsync("r1", "Alpha Room");
        await _sut.ToggleAsync("r2", "Beta Room");
        await _sut.ToggleAsync("r3", "Gamma Room");

        var deviceActions = Substitute.For<IDeviceActions>();
        deviceActions.DisplayActionSheetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string[]>())
            .Returns("Cancel");

        var outcome = await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            _sut, deviceActions, "r4", "Delta Room");

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(CompareAddOutcome.TrayFull));
            Assert.That(_sut.Items.Select(i => i.RoomId), Is.EqualTo(new[] { "r1", "r2", "r3" }));
        });
    }

    private sealed class InMemoryCompareTrayStore : ICompareTrayStore
    {
        public List<CompareTrayItem> SavedItems { get; } = [];

        public Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CompareTrayItem>>(SavedItems.ToList());

        public Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
        {
            SavedItems.Clear();
            SavedItems.AddRange(items);
            return Task.CompletedTask;
        }
    }
}
