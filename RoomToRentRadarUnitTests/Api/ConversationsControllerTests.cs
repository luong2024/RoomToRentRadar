using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NSubstitute;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US14 / T14.1: verifies route templates, authorization policies, and rate-limiting attributes on
/// <see cref="ConversationsController"/>.
/// </summary>
[TestFixture]
public class ConversationsControllerTests
{
    [Test]
    public void Controller_RequiresAuthorizationByDefault()
    {
        var authorize = typeof(ConversationsController).GetCustomAttribute<AuthorizeAttribute>();

        Assert.That(authorize, Is.Not.Null);
        Assert.That(authorize!.Policy, Is.Null);
    }

    [Test]
    public void Actions_DeclareExpectedRoutesPoliciesAndChatRateLimit()
    {
        var startMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.StartConversation))!;
        var listMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.ListMyConversations))!;
        var getMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.GetConversation))!;
        var messagesMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.GetConversationMessages))!;
        var sendMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.SendMessage))!;
        var readMethod = typeof(ConversationsController).GetMethod(nameof(ConversationsController.MarkConversationRead))!;

        Assert.Multiple(() =>
        {
            Assert.That(startMethod.GetCustomAttribute<HttpPostAttribute>()?.Template, Is.EqualTo("/api/rooms/{roomId}/conversations"));
            Assert.That(startMethod.GetCustomAttribute<AuthorizeAttribute>()?.Policy, Is.EqualTo(AuthorizationPolicies.StudentPolicy));

            Assert.That(listMethod.GetCustomAttribute<HttpGetAttribute>()?.Template, Is.EqualTo("/api/me/conversations"));
            Assert.That(getMethod.GetCustomAttribute<HttpGetAttribute>()?.Template, Is.EqualTo("/api/conversations/{conversationId}"));
            Assert.That(messagesMethod.GetCustomAttribute<HttpGetAttribute>()?.Template, Is.EqualTo("/api/conversations/{conversationId}/messages"));
            Assert.That(sendMethod.GetCustomAttribute<HttpPostAttribute>()?.Template, Is.EqualTo("/api/conversations/{conversationId}/messages"));
            Assert.That(sendMethod.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName, Is.EqualTo("chat"));
            Assert.That(readMethod.GetCustomAttribute<HttpPostAttribute>()?.Template, Is.EqualTo("/api/conversations/{conversationId}/read"));
        });
    }

    [Test]
    public void Constructor_NullDependency_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ConversationsController(
            null!,
            Substitute.For<IListMyConversationsUseCase>(),
            Substitute.For<IGetConversationUseCase>(),
            Substitute.For<IGetConversationMessagesUseCase>(),
            Substitute.For<ISendMessageUseCase>(),
            Substitute.For<IMarkConversationReadUseCase>()));
    }
}
