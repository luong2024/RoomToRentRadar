using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Tests.Inbound;

[TestFixture]
public sealed class ConversationsControllerTests
{
    [Test]
    public async Task CreateConversation_AuthenticatedStudent_UsesClaimIdentityAndReturnsCreated()
    {
        var userId = Guid.NewGuid();
        var create = new Mock<ICreateConversationUseCase>(MockBehavior.Strict);
        create.Setup(useCase => useCase.ExecuteAsync(userId, "room-001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Conversation(userId, Guid.NewGuid()));
        var controller = CreateController(create: create.Object, userId: userId);

        var result = await controller.CreateConversation(new CreateConversationRequest("room-001"), CancellationToken.None);

        Assert.That(result, Is.TypeOf<CreatedAtActionResult>());
        create.Verify(useCase => useCase.ExecuteAsync(userId, "room-001", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SendMessage_MissingTrustedIdentity_ReturnsUnauthorizedWithoutCallingUseCase()
    {
        var send = new Mock<ISendMessageUseCase>(MockBehavior.Strict);
        var controller = CreateController(send: send.Object, userId: null);

        var result = await controller.SendMessage("conversation-001", new SendMessageRequest("client-001", "hello"), CancellationToken.None);

        Assert.That(result, Is.TypeOf<UnauthorizedObjectResult>());
        send.VerifyNoOtherCalls();
    }

    [Test]
    public void CreateConversation_RequiresStudentOnlyPolicy()
    {
        var attributes = typeof(ConversationsController)
            .GetMethod(nameof(ConversationsController.CreateConversation))!
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>();

        Assert.That(attributes.Select(attribute => attribute.Policy), Does.Contain(AuthorizationPolicies.StudentOnly));
    }

    private static ConversationsController CreateController(
        ICreateConversationUseCase? create = null,
        ISendMessageUseCase? send = null,
        Guid? userId = null)
    {
        var controller = new ConversationsController(
            create ?? Mock.Of<ICreateConversationUseCase>(),
            Mock.Of<IGetConversationsUseCase>(),
            Mock.Of<IGetConversationDetailUseCase>(),
            Mock.Of<IGetMessagesUseCase>(),
            send ?? Mock.Of<ISendMessageUseCase>(),
            Mock.Of<IMarkConversationAsReadUseCase>(),
            Mock.Of<IGetUnreadCountUseCase>());
        var claims = userId is Guid id
            ? new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString("D")) }
            : [];
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")) }
        };
        return controller;
    }

    private static ConversationResponse Conversation(Guid tenantId, Guid landlordId) => new(
        "conversation-001", "room-001", tenantId, landlordId, null, null, null, 0, 0, 0,
        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
}
