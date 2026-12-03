using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Session;

namespace RoomToRentRadarUnitTests.ClientAdapters;

[TestFixture]
public class HouseRulesAcknowledgementTests
{
    private InMemoryPreferencesStore _preferences = null!;
    private HouseRulesAcknowledgement _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _preferences = new InMemoryPreferencesStore();
        _sut = new HouseRulesAcknowledgement(_preferences);
    }

    [Test]
    public void HasSeen_WhenUnseen_ReturnsFalse()
    {
        Assert.That(_sut.HasSeen("room-1"), Is.False);
    }

    [Test]
    public void MarkSeen_PersistsPerRoomUnderExpectedPreferenceKey()
    {
        _sut.MarkSeen("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasSeen("room-1"), Is.True);
            Assert.That(_sut.HasSeen("room-2"), Is.False);
            Assert.That(_preferences.GetString("SeenHouseRules:room-1"), Is.Not.Null.And.Not.Empty);
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public void HasSeenAndMarkSeen_WhenRoomIdIsEmptyOrWhitespace_ReturnsFalseAndDoesNotWrite(string invalidRoomId)
    {
        var spyPreferences = Substitute.For<IPreferencesStore>();
        var sut = new HouseRulesAcknowledgement(spyPreferences);

        sut.MarkSeen(invalidRoomId);

        Assert.That(sut.HasSeen(invalidRoomId), Is.False);
        spyPreferences.DidNotReceiveWithAnyArgs().SetString(default!, default!);
    }
}
