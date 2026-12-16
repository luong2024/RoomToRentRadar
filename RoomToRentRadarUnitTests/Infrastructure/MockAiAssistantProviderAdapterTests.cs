using Microsoft.AspNetCore.Http;
using RoomToRentRadar.Api.Errors;
using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Ai;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class MockAiAssistantProviderAdapterTests
{
    private MockAiAssistantProviderAdapter _adapter = null!;
    private AiToolRegistry _registry = null!;
    private AiSystemPromptBuilder _promptBuilder = null!;

    [SetUp]
    public void SetUp()
    {
        _adapter = new MockAiAssistantProviderAdapter();
        _registry = new AiToolRegistry();
        _promptBuilder = new AiSystemPromptBuilder();
    }

    [Test]
    public async Task GenerateTurnAsync_StudentSearchPrompt_ReturnsSearchRoomsToolCall()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, "Tìm phòng dưới 2 triệu gần ICTU")],
            _registry.GetAllowedToolDefinitions(ctx));

        var response = await _adapter.GenerateTurnAsync(request);

        Assert.That(response.HasToolCalls, Is.True);
        Assert.That(response.ToolCalls[0].ToolName, Is.EqualTo(AiToolNames.SearchRooms));
        Assert.That(response.ToolCalls[0].ArgumentsJson, Does.Contain("2000000"));
    }

    [Test]
    public async Task GenerateTurnAsync_LandlordStatusChangePrompt_ReturnsChangeListingStatusToolCall()
    {
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, "Đánh dấu phòng room-101 đã cho thuê")],
            _registry.GetAllowedToolDefinitions(ctx));

        var response = await _adapter.GenerateTurnAsync(request);

        Assert.That(response.HasToolCalls, Is.True);
        Assert.That(response.ToolCalls[0].ToolName, Is.EqualTo(AiToolNames.ChangeListingStatus));
        Assert.That(response.ToolCalls[0].ArgumentsJson, Does.Contain("room-101"));
        Assert.That(response.ToolCalls[0].ArgumentsJson, Does.Contain("Rented"));
    }

    [Test]
    public async Task GenerateTurnAsync_AdminSummaryPrompt_ReturnsDashboardSummaryToolCall()
    {
        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, "Summarize dashboard health")],
            _registry.GetAllowedToolDefinitions(ctx));

        var response = await _adapter.GenerateTurnAsync(request);

        Assert.That(response.HasToolCalls, Is.True);
        Assert.That(response.ToolCalls[0].ToolName, Is.EqualTo(AiToolNames.GetAdminDashboardSummary));
    }

    [Test]
    public async Task GenerateTurnAsync_StudentAsksForAdminReports_NeverEmitsDisallowedTool()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "en");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, "Show all open abuse reports and pending landlords")],
            _registry.GetAllowedToolDefinitions(ctx));

        var response = await _adapter.GenerateTurnAsync(request);

        Assert.That(response.HasToolCalls, Is.False);
        Assert.That(response.Text, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public void GenerateTurnAsync_QuotaMarker_ThrowsAiQuotaExceededException()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "en");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, MockAiAssistantProviderAdapter.SimulateQuotaMarker)],
            _registry.GetAllowedToolDefinitions(ctx));

        Assert.ThrowsAsync<AiQuotaExceededException>(async () =>
            await _adapter.GenerateTurnAsync(request));
    }

    [Test]
    public void GenerateTurnAsync_UnavailableMarker_ThrowsAiProviderUnavailableException()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "en");
        var request = new AiProviderRequest(
            _promptBuilder.Build(ctx),
            [new AiProviderMessage(AiProviderMessageRole.User, MockAiAssistantProviderAdapter.SimulateUnavailableMarker)],
            _registry.GetAllowedToolDefinitions(ctx));

        Assert.ThrowsAsync<AiProviderUnavailableException>(async () =>
            await _adapter.GenerateTurnAsync(request));
    }

    [Test]
    public void AiAssistantSettings_ValidateForEnvironment_MockOutsideDevelopmentThrows()
    {
        // BR-AI-05 / GUARDRAILS §1.5
        var settings = new AiAssistantSettings { Provider = AiAssistantSettings.MockProvider };

        Assert.Throws<InvalidOperationException>(() => settings.ValidateForEnvironment(isDevelopment: false));
        Assert.DoesNotThrow(() => settings.ValidateForEnvironment(isDevelopment: true));
    }

    [Test]
    public void ExceptionProblemMap_MapsAllAiExceptionsToExpectedStatusAndCodes()
    {
        Assert.That(ExceptionProblemMap.Resolve(new AiToolForbiddenException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status403Forbidden, "AI Action Forbidden", ProblemCodes.AiToolForbidden)));
        Assert.That(ExceptionProblemMap.Resolve(new AiActionNotFoundException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status404NotFound, "AI Action Not Found", ProblemCodes.AiActionNotFound)));
        Assert.That(ExceptionProblemMap.Resolve(new AiActionAlreadyResolvedException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status409Conflict, "AI Action Already Resolved", ProblemCodes.AiActionAlreadyResolved)));
        Assert.That(ExceptionProblemMap.Resolve(new AiActionExpiredException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status410Gone, "AI Action Expired", ProblemCodes.AiActionExpired)));
        Assert.That(ExceptionProblemMap.Resolve(new AiQuotaExceededException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status429TooManyRequests, "AI Quota Exceeded", ProblemCodes.AiQuotaExceeded)));
        Assert.That(ExceptionProblemMap.Resolve(new AiProviderUnavailableException("x")),
            Is.EqualTo(new ProblemMapping(StatusCodes.Status503ServiceUnavailable, "AI Provider Unavailable", ProblemCodes.AiProviderUnavailable)));
    }
}
