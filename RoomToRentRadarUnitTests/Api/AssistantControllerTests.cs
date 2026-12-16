using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public sealed class AssistantControllerTests
{
    private ISendAssistantMessageUseCase _sendMessage = null!;
    private IConfirmAssistantActionUseCase _confirmAction = null!;
    private ICancelAssistantActionUseCase _cancelAction = null!;
    private IListAssistantConversationsUseCase _listConversations = null!;
    private IGetAssistantConversationMessagesUseCase _getMessages = null!;
    private AssistantController _controller = null!;

    [SetUp]
    public void SetUp()
    {
        _sendMessage = Substitute.For<ISendAssistantMessageUseCase>();
        _confirmAction = Substitute.For<IConfirmAssistantActionUseCase>();
        _cancelAction = Substitute.For<ICancelAssistantActionUseCase>();
        _listConversations = Substitute.For<IListAssistantConversationsUseCase>();
        _getMessages = Substitute.For<IGetAssistantConversationMessagesUseCase>();

        _controller = new AssistantController(
            _sendMessage,
            _confirmAction,
            _cancelAction,
            _listConversations,
            _getMessages);
    }

    [Test]
    public async Task SendMessage_AnonymousCaller_ResolvesGuestRole()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) }
        };

        SendAssistantMessageCommand? captured = null;
        _sendMessage.ExecuteAsync(Arg.Do<SendAssistantMessageCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(new AssistantMessageResponseDto(null, null, "ok", AssistantEffectiveRole.Guest, [], null, [], false, DateTimeOffset.UtcNow));

        await _controller.SendMessage(new SendAssistantMessageRequest("Find rooms"));

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.ActorUserId, Is.Null);
        Assert.That(captured.EffectiveRole, Is.EqualTo(AssistantEffectiveRole.Guest));
        Assert.That(captured.IsVerifiedLandlord, Is.False);
    }

    [Test]
    public async Task SendMessage_VerifiedLandlordJwt_ResolvesLandlordAndVerifiedFlag()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "ll-42"),
            new Claim(ClaimTypes.Role, nameof(UserRole.Landlord)),
            new Claim(AuthorizationPolicies.VerifiedClaimType, "true")
        };
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))
            }
        };

        SendAssistantMessageCommand? captured = null;
        _sendMessage.ExecuteAsync(Arg.Do<SendAssistantMessageCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(new AssistantMessageResponseDto("c1", "m1", "ok", AssistantEffectiveRole.Landlord, [], null, [], false, DateTimeOffset.UtcNow));

        await _controller.SendMessage(new SendAssistantMessageRequest("My listings"));

        Assert.That(captured!.ActorUserId, Is.EqualTo("ll-42"));
        Assert.That(captured.EffectiveRole, Is.EqualTo(AssistantEffectiveRole.Landlord));
        Assert.That(captured.IsVerifiedLandlord, Is.True);
    }

    [Test]
    public async Task SendMessage_AdminJwt_ResolvesAdminRole()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "adm-1"),
            new Claim(ClaimTypes.Role, nameof(UserRole.Admin))
        };
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))
            }
        };

        SendAssistantMessageCommand? captured = null;
        _sendMessage.ExecuteAsync(Arg.Do<SendAssistantMessageCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(new AssistantMessageResponseDto("c1", "m1", "ok", AssistantEffectiveRole.Admin, [], null, [], false, DateTimeOffset.UtcNow));

        await _controller.SendMessage(new SendAssistantMessageRequest("Summary"));

        Assert.That(captured!.ActorUserId, Is.EqualTo("adm-1"));
        Assert.That(captured.EffectiveRole, Is.EqualTo(AssistantEffectiveRole.Admin));
    }

    [Test]
    public async Task CancelAction_StudentJwt_PassesStudentRoleToUseCase()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "stu-7"),
            new Claim(ClaimTypes.Role, nameof(UserRole.Student))
        };
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))
            }
        };

        CancelAssistantActionCommand? captured = null;
        _cancelAction.ExecuteAsync(Arg.Do<CancelAssistantActionCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(new AssistantActionExecutionDto("act-1", AssistantPendingActionStatus.Cancelled, "Cancelled", []));

        await _controller.CancelAction("act-1", "en");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.ActionId, Is.EqualTo("act-1"));
        Assert.That(captured.ActorUserId, Is.EqualTo("stu-7"));
        Assert.That(captured.EffectiveRole, Is.EqualTo(AssistantEffectiveRole.Student));
        Assert.That(captured.Locale, Is.EqualTo("en"));
    }

    [Test]
    public void AssistantController_ProtectedEndpoints_RequireAuthorizeAttribute()
    {
        // UC-51, UC-52 E1, BR-AI-01: only SendMessage allows anonymous Guest callers
        var type = typeof(AssistantController);

        Assert.That(
            type.GetMethod(nameof(AssistantController.SendMessage))!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), true),
            Has.Length.EqualTo(1));

        foreach (var methodName in new[]
        {
            nameof(AssistantController.ListConversations),
            nameof(AssistantController.GetConversationMessages),
            nameof(AssistantController.ConfirmAction),
            nameof(AssistantController.CancelAction)
        })
        {
            var attrs = type.GetMethod(methodName)!.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true);
            Assert.That(attrs, Has.Length.EqualTo(1), $"{methodName} must require [Authorize].");
        }
    }
}
