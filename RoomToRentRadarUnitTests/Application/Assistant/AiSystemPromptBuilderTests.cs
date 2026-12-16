using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadarUnitTests.Application.Assistant;

[TestFixture]
public sealed class AiSystemPromptBuilderTests
{
    private AiSystemPromptBuilder _builder = null!;

    [SetUp]
    public void SetUp()
    {
        _builder = new AiSystemPromptBuilder();
    }

    [Test]
    public void Build_StudentVietnameseWithCampuses_IncludesRoleLocaleCampusesAndGuardrails()
    {
        var ctx = new AiExecutionContext("stu-1", AssistantEffectiveRole.Student, false, "vi", "explore");
        var campuses = new Dictionary<string, string>
        {
            ["ICTU"] = "campus-ictu",
            ["TNUS"] = "campus-tnus"
        };

        var prompt = _builder.Build(ctx, campuses);

        Assert.That(prompt, Does.Contain("EffectiveRole: Student"));
        Assert.That(prompt, Does.Contain("Vietnamese (vi-VN)"));
        Assert.That(prompt, Does.Contain("ICTU=campus-ictu"));
        Assert.That(prompt, Does.Contain("UNTRUSTED DATA"));
        Assert.That(prompt, Does.Contain("tap Confirm"));
    }

    [Test]
    public void Build_UnverifiedLandlordEnglish_MentionsVerificationRequirement()
    {
        var ctx = new AiExecutionContext("ll-unverified", AssistantEffectiveRole.Landlord, IsVerifiedLandlord: false, "en", "my-listings");

        var prompt = _builder.Build(ctx);

        Assert.That(prompt, Does.Contain("IsVerifiedLandlord: false"));
        Assert.That(prompt, Does.Contain("English (en-US)"));
        Assert.That(prompt, Does.Contain("admin landlord verification"));
    }

    [Test]
    public void AiToolOutputSanitizer_WrapUntrustedResult_ContainsNoticeAndCapsLength()
    {
        var oversized = new string('x', AiToolOutputSanitizer.MaxSerializedCharacters + 500);

        var wrapped = AiToolOutputSanitizer.WrapUntrustedResult("search_rooms", new { text = oversized });

        Assert.That(wrapped, Does.Contain("UNTRUSTED_DATA_ONLY"));
        Assert.That(wrapped, Does.Contain("truncatedPreview"));
    }
}
