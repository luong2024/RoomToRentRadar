using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Application.Assistant;

[TestFixture]
public sealed class AiToolRegistryTests
{
    private AiToolRegistry _registry = null!;

    [SetUp]
    public void SetUp()
    {
        _registry = new AiToolRegistry();
    }

    [Test]
    public void AllTools_ContainsExact15CatalogTools()
    {
        Assert.That(_registry.AllTools.Count, Is.EqualTo(15));
    }

    [Test]
    public void GetAllowedToolDefinitions_Guest_OnlyReceivesGuestAndStudentReadOrClientTools()
    {
        var ctx = new AiExecutionContext(null, AssistantEffectiveRole.Guest, false, "vi");

        var tools = _registry.GetAllowedToolDefinitions(ctx).Select(t => t.Name).ToArray();

        Assert.That(tools, Is.EquivalentTo(new[]
        {
            AiToolNames.SearchRooms,
            AiToolNames.GetRoomDetail,
            AiToolNames.CompareRooms,
            AiToolNames.PrefillSearchFilters,
            AiToolNames.NavigateStudentScreen
        }));
    }

    [Test]
    public void GetAllowedToolDefinitions_Landlord_OnlyReceivesLandlordTools()
    {
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");

        var tools = _registry.GetAllowedToolDefinitions(ctx).Select(t => t.Name).ToArray();

        Assert.That(tools, Is.EquivalentTo(new[]
        {
            AiToolNames.ListMyListings,
            AiToolNames.GetMyListing,
            AiToolNames.NavigateMyListings,
            AiToolNames.DraftListingInfo,
            AiToolNames.DraftHouseRules,
            AiToolNames.ChangeListingStatus
        }));
    }

    [Test]
    public void GetAllowedToolDefinitions_Admin_OnlyReceivesAdminTools()
    {
        var ctx = new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en");

        var tools = _registry.GetAllowedToolDefinitions(ctx).Select(t => t.Name).ToArray();

        Assert.That(tools, Is.EquivalentTo(new[]
        {
            AiToolNames.GetAdminDashboardSummary,
            AiToolNames.ListPendingLandlords,
            AiToolNames.ListOpenReports,
            AiToolNames.NavigateAdminScreen
        }));
    }

    [TestCase(AssistantEffectiveRole.Guest, null, AiToolNames.ChangeListingStatus)]
    [TestCase(AssistantEffectiveRole.Guest, null, AiToolNames.ListMyListings)]
    [TestCase(AssistantEffectiveRole.Guest, null, AiToolNames.ListOpenReports)]
    [TestCase(AssistantEffectiveRole.Student, "stu-1", AiToolNames.ChangeListingStatus)]
    [TestCase(AssistantEffectiveRole.Student, "stu-1", AiToolNames.DraftListingInfo)]
    [TestCase(AssistantEffectiveRole.Student, "stu-1", AiToolNames.ListPendingLandlords)]
    [TestCase(AssistantEffectiveRole.Landlord, "ll-1", AiToolNames.ListOpenReports)]
    [TestCase(AssistantEffectiveRole.Landlord, "ll-1", AiToolNames.GetAdminDashboardSummary)]
    [TestCase(AssistantEffectiveRole.Admin, "adm-1", AiToolNames.ChangeListingStatus)]
    [TestCase(AssistantEffectiveRole.Admin, "adm-1", AiToolNames.SearchRooms)]
    public void EnsureToolAllowed_CrossRoleEscalation_ThrowsAiToolForbiddenException(
        AssistantEffectiveRole role,
        string? userId,
        string forbiddenTool)
    {
        // BR-AI-01: strict defense-in-depth RBAC gate.
        var ctx = new AiExecutionContext(userId, role, role == AssistantEffectiveRole.Landlord, "vi");

        Assert.Throws<AiToolForbiddenException>(() => _registry.EnsureToolAllowed(ctx, forbiddenTool));
    }

    [Test]
    public void ChangeListingStatus_RequiresConfirmationIsTrue()
    {
        var ctx = new AiExecutionContext("ll-1", AssistantEffectiveRole.Landlord, true, "vi");

        var descriptor = _registry.EnsureToolAllowed(ctx, AiToolNames.ChangeListingStatus);

        Assert.That(descriptor.Kind, Is.EqualTo(AssistantToolKind.ServerWrite));
        Assert.That(descriptor.RequiresConfirmation, Is.True);
    }

    [Test]
    public void GetQuickPrompts_AdaptsToRoleAndLocale()
    {
        var viStudent = _registry.GetQuickPrompts(new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi"));
        var enAdmin = _registry.GetQuickPrompts(new AiExecutionContext("adm-1", AssistantEffectiveRole.Admin, false, "en"));

        Assert.That(viStudent, Is.Not.Empty);
        Assert.That(viStudent.Any(p => p.Contains("ICTU", StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(enAdmin, Is.Not.Empty);
        Assert.That(enAdmin.Any(p => p.Contains("pending landlord", StringComparison.OrdinalIgnoreCase)), Is.True);
    }
}
