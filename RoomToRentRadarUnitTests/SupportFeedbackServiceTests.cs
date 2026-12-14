using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Support;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US15 / T15.2 — API góp ý (Gmail) &amp; FAQ cho Support Center.</summary>
public class SupportFeedbackServiceTests
{
    private const string ValidContent = "App rất hữu ích, mong có thêm bộ lọc theo hướng phòng.";

    private readonly InMemorySupportFeedbackRepository _repository = new();
    private readonly RecordingInboxSender _inbox = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));
    private readonly SupportOptions _options = new() { MaxFeedbackPerWindow = 2, RateLimitWindowMinutes = 60 };

    private SupportFeedbackService CreateService(ISupportInboxSender? sender = null) => new(
        _repository,
        sender ?? _inbox,
        Options.Create(_options),
        _clock,
        NullLogger<SupportFeedbackService>.Instance);

    [Fact]
    public async Task Submit_Valid_StoresTicketAndForwardsToConfiguredInbox()
    {
        var response = await CreateService().SubmitAsync(
            new SupportFeedbackRequest { Email = "  SinhVien@Gmail.com ", Content = $"  {ValidContent}  ", Recipient = "attacker@evil.com" },
            "user-1");

        response.TicketId.Should().StartWith("fb-");
        response.Status.Should().Be(SupportFeedbackStatus.Received);
        response.Message.Should().Be(SupportFeedbackService.ConfirmationMessage);
        response.CreatedAt.Should().Be(_clock.GetUtcNow());

        var stored = (await _repository.GetAllAsync()).Should().ContainSingle().Subject;
        stored.Email.Should().Be("sinhvien@gmail.com");
        stored.Content.Should().Be(ValidContent);
        stored.UserId.Should().Be("user-1");

        // Server luôn gửi tới hộp thư cấu hình, bỏ qua recipient do client gửi lên.
        _inbox.Sent.Should().ContainSingle().Which.Inbox.Should().Be(_options.InboxEmail);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("a@b")]
    [InlineData("Tên <a@gmail.com>")]
    [InlineData("a b@gmail.com")]
    public async Task Submit_InvalidEmail_ThrowsValidation(string email)
    {
        var act = () => CreateService().SubmitAsync(new SupportFeedbackRequest { Email = email, Content = ValidContent }, null);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("email");
        _inbox.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ngắn   ")]
    public async Task Submit_ContentTooShort_ThrowsValidation(string content)
    {
        var act = () => CreateService().SubmitAsync(new SupportFeedbackRequest { Email = "a@gmail.com", Content = content }, null);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("content");
    }

    [Fact]
    public async Task Submit_ContentTooLong_ThrowsValidation()
    {
        var act = () => CreateService().SubmitAsync(
            new SupportFeedbackRequest { Email = "a@gmail.com", Content = new string('x', SupportFeedbackRequest.MaxContentLength + 1) },
            null);

        (await act.Should().ThrowAsync<RequestValidationException>()).Which.Errors.Should().ContainKey("content");
    }

    [Fact]
    public async Task Submit_OverRateLimit_Throws_ThenAllowsAfterWindow()
    {
        var service = CreateService();
        var request = new SupportFeedbackRequest { Email = "spam@gmail.com", Content = ValidContent };
        await service.SubmitAsync(request, null);
        // Giới hạn tính theo email đã chuẩn hóa (không phân biệt hoa thường).
        await service.SubmitAsync(new SupportFeedbackRequest { Email = "SPAM@gmail.com", Content = ValidContent }, null);

        var act = () => service.SubmitAsync(request, null);
        await act.Should().ThrowAsync<SupportFeedbackRateLimitException>();

        // Email khác không bị ảnh hưởng.
        await service.SubmitAsync(new SupportFeedbackRequest { Email = "other@gmail.com", Content = ValidContent }, null);

        _clock.Advance(TimeSpan.FromMinutes(61));
        (await service.SubmitAsync(request, null)).Status.Should().Be(SupportFeedbackStatus.Received);
    }

    [Fact]
    public async Task Submit_InboxFails_KeepsFeedbackAsQueued()
    {
        var response = await CreateService(new FailingInboxSender()).SubmitAsync(
            new SupportFeedbackRequest { Email = "a@gmail.com", Content = ValidContent }, null);

        response.Status.Should().Be(SupportFeedbackStatus.Queued);
        response.Message.Should().Be(SupportFeedbackService.QueuedMessage);
        (await _repository.GetAllAsync()).Should().ContainSingle().Which.Status.Should().Be(SupportFeedbackStatus.Queued);
    }

    [Fact]
    public void GetFaq_NoFilter_ReturnsWholeCatalog()
    {
        CreateService().GetFaq(null, null).Should().HaveCount(SupportFaqCatalog.Items.Count).And.HaveCountGreaterThanOrEqualTo(5);
        SupportFaqCatalog.Items.Select(i => i.Id).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("ban do")]
    [InlineData("BẢN ĐỒ")]
    public void GetFaq_KeywordIgnoresDiacriticsAndCase(string query)
    {
        var items = CreateService().GetFaq(query, null);

        items.Should().NotBeEmpty();
        items.Select(i => i.Id).Should().Contain("faq-safety-map");
    }

    [Fact]
    public void GetFaq_CategoryFilter_AcceptsUnaccentedName()
    {
        var items = CreateService().GetFaq(null, "chu tro");

        items.Should().NotBeEmpty().And.OnlyContain(i => i.Category == SupportFaqCatalog.Landlord);
    }

    [Fact]
    public void GetFaq_UnknownCategory_ThrowsValidation()
    {
        var act = () => CreateService().GetFaq(null, "Thanh toán");

        act.Should().Throw<RequestValidationException>().Which.Errors.Should().ContainKey("category");
    }

    [Fact]
    public void GetContactInfo_ReturnsHotlineZaloAndInbox()
    {
        var info = CreateService().GetContactInfo();

        info.Hotline.Should().Be("1900 6868");
        info.Zalo.Should().NotBeNullOrWhiteSpace();
        info.SupportEmail.Should().Be(_options.InboxEmail);
        info.ReportListingPath.Should().Contain("/reports");
    }

    [Fact]
    public async Task GetInbox_NewestFirst()
    {
        var service = CreateService();
        await service.SubmitAsync(new SupportFeedbackRequest { Email = "first@gmail.com", Content = ValidContent }, null);
        _clock.Advance(TimeSpan.FromMinutes(5));
        await service.SubmitAsync(new SupportFeedbackRequest { Email = "second@gmail.com", Content = ValidContent }, null);

        var inbox = await service.GetInboxAsync();

        inbox.TotalCount.Should().Be(2);
        inbox.Items.Select(i => i.Email).Should().Equal("second@gmail.com", "first@gmail.com");
    }

    [Theory]
    [InlineData("a.nguyen@gmail.com", "a***@gmail.com")]
    [InlineData("x@ictu.edu.vn", "***@ictu.edu.vn")]
    public void MaskEmail_HidesLocalPart(string email, string expected) =>
        LoggingSupportInboxSender.MaskEmail(email).Should().Be(expected);

    [Fact]
    public async Task Controller_Submit_Returns201_AndRateLimitReturns429()
    {
        var controller = CreateController(CreateService(), headers: []);
        var request = new SupportFeedbackRequest { Email = "c@gmail.com", Content = ValidContent };

        (await controller.SubmitFeedback(request, CancellationToken.None)).Result
            .Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status201Created);
        await controller.SubmitFeedback(request, CancellationToken.None);

        (await controller.SubmitFeedback(request, CancellationToken.None)).Result
            .Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
    }

    [Fact]
    public async Task Controller_Inbox_RequiresModerator()
    {
        var service = CreateService();

        var anonymous = await CreateController(service, headers: []).GetInbox(CancellationToken.None);
        anonymous.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        var student = await CreateController(service, new() { [ControllerIdentityHelper.UserIdHeader] = "usr-1" })
            .GetInbox(CancellationToken.None);
        student.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        var moderator = await CreateController(service, new()
        {
            [ControllerIdentityHelper.UserIdHeader] = "mod-1",
            [ControllerIdentityHelper.UserRoleHeader] = "Moderator"
        }).GetInbox(CancellationToken.None);
        moderator.Result.Should().BeOfType<OkObjectResult>();
    }

    private static SupportFeedbackController CreateController(ISupportFeedbackService service, Dictionary<string, string> headers)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        foreach (var (key, value) in headers)
        {
            httpContext.Request.Headers[key] = value;
        }

        return new SupportFeedbackController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
    }

    private sealed class RecordingInboxSender : ISupportInboxSender
    {
        public List<(SupportFeedbackDocument Feedback, string Inbox)> Sent { get; } = [];

        public Task SendAsync(SupportFeedbackDocument feedback, string inboxEmail, CancellationToken cancellationToken = default)
        {
            Sent.Add((feedback, inboxEmail));
            return Task.CompletedTask;
        }
    }

    private sealed class FailingInboxSender : ISupportInboxSender
    {
        public Task SendAsync(SupportFeedbackDocument feedback, string inboxEmail, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("SMTP down");
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
