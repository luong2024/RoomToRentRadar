using NSubstitute;
using RoomToRentRadar.Application.UseCases.Assistant;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Assistant;

[TestFixture]
public sealed class AssistantConversationHistoryUseCaseTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    private IAssistantConversationRepository _conversations = null!;
    private IAssistantPendingActionRepository _pendingActions = null!;
    private IClock _clock = null!;
    private ListAssistantConversationsUseCase _listSut = null!;
    private GetAssistantConversationMessagesUseCase _getMessagesSut = null!;

    [SetUp]
    public void SetUp()
    {
        _conversations = Substitute.For<IAssistantConversationRepository>();
        _pendingActions = Substitute.For<IAssistantPendingActionRepository>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(BaseUtc.AddMinutes(10));

        _listSut = new ListAssistantConversationsUseCase(_conversations);
        _getMessagesSut = new GetAssistantConversationMessagesUseCase(_conversations, _pendingActions, _clock);
    }

    [Test]
    public async Task ListConversations_ValidPaging_ReturnsProjectedPage()
    {
        var conv = AssistantConversation.Create("c1", "u1", "Tìm phòng gần ICTU", new DateTimeOffset(BaseUtc, TimeSpan.Zero));
        _conversations.ListForUserAsync("u1", 1, 20, Arg.Any<CancellationToken>())
            .Returns(([conv], 1));

        var result = await _listSut.ExecuteAsync(new ListAssistantConversationsQuery("u1", 1, 20));

        Assert.That(result.TotalCount, Is.EqualTo(1));
        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.Items[0].Id, Is.EqualTo("c1"));
        Assert.That(result.Items[0].Title, Is.EqualTo("Tìm phòng gần ICTU"));
    }

    [TestCase(0, 20)]
    [TestCase(1, 0)]
    [TestCase(1, 51)]
    public async Task ListConversations_InvalidPaging_ThrowsDomainValidationException(int pageNumber, int pageSize)
    {
        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _listSut.ExecuteAsync(new ListAssistantConversationsQuery("u1", pageNumber, pageSize)));
    }

    [Test]
    public async Task GetMessages_OtherUsersConversation_ThrowsEntityNotFoundException()
    {
        _conversations.GetByIdForUserAsync("c-other", "u1", Arg.Any<CancellationToken>())
            .Returns((AssistantConversation?)null);

        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await _getMessagesSut.ExecuteAsync(new GetAssistantConversationMessagesQuery("u1", "c-other", 1, 50)));
    }

    [TestCase(0, 50)]
    [TestCase(1, 0)]
    [TestCase(1, 101)]
    public async Task GetMessages_InvalidPaging_ThrowsDomainValidationException(int pageNumber, int pageSize)
    {
        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _getMessagesSut.ExecuteAsync(new GetAssistantConversationMessagesQuery("u1", "c1", pageNumber, pageSize)));
    }

    [Test]
    public async Task GetMessages_WithExpiredPendingAction_ProjectsEffectiveStatusExpired()
    {
        var created = new DateTimeOffset(BaseUtc, TimeSpan.Zero);
        var conv = AssistantConversation.Create("c1", "u1", "Đổi trạng thái", created);
        var msg = AssistantMessage.Create("m1", "c1", AssistantMessageSender.Assistant, "Confirm?", created, null, "act-1");
        var pending = AssistantPendingAction.Create(
            "act-1", "c1", "u1", AssistantEffectiveRole.Landlord, "change_listing_status",
            "{\"roomId\":\"r1\",\"targetStatus\":\"Rented\"}", "Title", "Summary", "[]", "r1", "1", created);

        _conversations.GetByIdForUserAsync("c1", "u1", Arg.Any<CancellationToken>()).Returns(conv);
        _conversations.ListMessagesAsync("c1", 1, 50, Arg.Any<CancellationToken>()).Returns(([msg], 1));
        _pendingActions.GetByIdsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, AssistantPendingAction> { ["act-1"] = pending });

        var result = await _getMessagesSut.ExecuteAsync(new GetAssistantConversationMessagesQuery("u1", "c1", 1, 50));

        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.Items[0].PendingAction, Is.Not.Null);
        Assert.That(result.Items[0].PendingAction!.Status, Is.EqualTo(AssistantPendingActionStatus.Expired));
    }
}
