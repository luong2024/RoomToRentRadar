using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using Xunit;

namespace RoomToRentRadarUnitTests;

public class SupportCenterViewModelTests
{
    private sealed class RecordingSupportCenterService : ISupportCenterService
    {
        public string? LastMessage { get; private set; }
        public IReadOnlyList<SupportChatTurnContract>? LastHistory { get; private set; }
        public int SubmitFeedbackCallCount { get; private set; }
        public Exception? FeedbackExceptionToThrow { get; set; }
        public SupportContactInfoContract ContactsToReturn { get; set; } = new()
        {
            Hotline = "1900 6868",
            HotlineHours = "08:00 – 21:00",
            Zalo = "0984.112.999",
            SupportEmail = "roomtorentradar.g3@gmail.com"
        };

        public Task<SupportChatResponseContract> AskChatAsync(
            string message,
            IReadOnlyList<SupportChatTurnContract>? history = null,
            CancellationToken cancellationToken = default)
        {
            LastMessage = message;
            LastHistory = history;

            return Task.FromResult(new SupportChatResponseContract
            {
                Reply = "Có 1 phòng phù hợp gần ICTU.",
                ReplySource = "ai",
                SuggestedListings =
                [
                    new()
                    {
                        Id = "room-2026-001",
                        Title = "Phòng khép kín Ngõ 118 Z115",
                        Rent = 1_450_000m,
                        DistanceMeters = 320
                    }
                ]
            });
        }

        public Task<SupportFeedbackResponseContract> SubmitFeedbackAsync(string email, string content, CancellationToken cancellationToken = default)
        {
            SubmitFeedbackCallCount++;
            if (FeedbackExceptionToThrow is not null)
            {
                throw FeedbackExceptionToThrow;
            }

            return Task.FromResult(new SupportFeedbackResponseContract
            {
                TicketId = "FB-1",
                Message = "OK",
                Status = "Received",
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        public Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SupportFaqItemContract>>([]);

        public Task<SupportContactInfoContract> GetContactsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(ContactsToReturn);
    }

    [Fact]
    public async Task SupportDrawer_OpenCloseAndMenuActions_UpdatesStateAndToasts()
    {
        var vm = new SupportCenterViewModel(new MockSupportCenterService());

        vm.IsDrawerOpen.Should().BeFalse();
        vm.OpenDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeTrue();
        vm.DrawerTitle.Should().Be("Trung tâm hỗ trợ");

        vm.CallHotlineCommand.Execute(null);
        vm.HasToast.Should().BeTrue();
        vm.ToastMessage.Should().Contain(SupportCenterViewModel.SupportHotline);

        vm.CopyHotlinePhoneCommand.Execute(null);
        vm.ToastMessage.Should().Contain(SupportCenterViewModel.SupportPhone);

        await vm.ShowFaqCommand.ExecuteAsync(null);
        vm.ToastMessage.Should().Contain("FAQ");

        vm.ReportIssueCommand.Execute(null);
        vm.ToastMessage.Should().Contain("Group 3");

        vm.CloseDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeFalse();
    }

    [Fact]
    public async Task DrawerNavigation_And_AiChatPrompt_AppendsUserAndBotRepliesWithSuggestions()
    {
        var recorder = new RecordingSupportCenterService();
        var vm = new SupportCenterViewModel(recorder);

        vm.IsDrawerOpen.Should().BeFalse();
        vm.OpenDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeTrue();
        vm.IsMenuView.Should().BeTrue();

        vm.OpenChatViewCommand.Execute(null);
        vm.IsChatView.Should().BeTrue();
        vm.CanGoBack.Should().BeTrue();
        vm.DrawerTitle.Should().Be("Chat bot AI");

        var initialCount = vm.ChatMessages.Count;
        await vm.SendQuickPromptCommand.ExecuteAsync("Tìm phòng dưới 2 triệu gần ICTU");

        vm.ChatMessages.Count.Should().Be(initialCount + 2);
        vm.ChatMessages[^2].IsUser.Should().BeTrue();
        vm.ChatMessages[^1].IsUser.Should().BeFalse();
        vm.ChatMessages[^1].SenderLabel.Should().Contain("Claude");
        vm.ChatMessages[^1].Text.Should().Contain("Ngõ 118 Z115");

        // Lượt hỏi tiếp theo phải gửi kèm lịch sử hội thoại
        await vm.SendQuickPromptCommand.ExecuteAsync("Còn phòng nào rẻ hơn không?");
        recorder.LastMessage.Should().Be("Còn phòng nào rẻ hơn không?");
        recorder.LastHistory.Should().NotBeNull();
        recorder.LastHistory!.Count.Should().Be(2);
        recorder.LastHistory[0].Role.Should().Be("user");
        recorder.LastHistory[1].Role.Should().Be("assistant");

        vm.ShowMenuCommand.Execute(null);
        vm.IsMenuView.Should().BeTrue();

        vm.CloseDrawerCommand.Execute(null);
        vm.IsDrawerOpen.Should().BeFalse();
    }

    [Fact]
    public async Task AiChat_BlocksMessageExceeding500Chars_AndMatchesT15_1JsonContracts()
    {
        var recorder = new RecordingSupportCenterService();
        var vm = new SupportCenterViewModel(recorder);

        await vm.SendQuickPromptCommand.ExecuteAsync(new string('a', 501));
        recorder.LastMessage.Should().BeNull();
        vm.HasToast.Should().BeTrue();
        vm.ToastMessage.Should().Contain("500");

        var reqJson = JsonSerializer.Serialize(SupportChatLimitsContract.BuildBoundedRequest(
            "Phòng dưới 2 triệu gần trường",
            [new SupportChatTurnContract { Role = "user", Text = "Xin chào" }]));
        using var reqDoc = JsonDocument.Parse(reqJson);
        var reqRoot = reqDoc.RootElement;
        reqRoot.GetProperty("message").GetString().Should().Be("Phòng dưới 2 triệu gần trường");
        reqRoot.GetProperty("history").GetArrayLength().Should().Be(1);
        reqRoot.GetProperty("history")[0].GetProperty("role").GetString().Should().Be("user");
        reqRoot.GetProperty("history")[0].GetProperty("text").GetString().Should().Be("Xin chào");
        reqRoot.GetProperty("campusId").GetString().Should().Be("ictu-main");
        reqRoot.TryGetProperty("question", out _).Should().BeFalse();

        const string backendResponseJson = """
        {
          "reply": "Có 1 phòng dưới 2 triệu gần ICTU.",
          "replySource": "rule",
          "suggestedListings": [
            {
              "id": "room-2026-001",
              "campusId": "ictu-main",
              "title": "Studio Ngõ 18 Z115",
              "rent": 1800000,
              "area": 22.5,
              "distanceMeters": 400,
              "roomType": "Studio",
              "address": "Ngõ 18 Z115",
              "status": "Available",
              "isVerified": true
            }
          ],
          "criteria": { "maxRent": 2000000, "maxDistanceMeters": 800 },
          "quickPrompts": ["Phòng dưới 1.5 triệu"]
        }
        """;

        var dto = JsonSerializer.Deserialize<SupportChatResponseContract>(backendResponseJson)!;
        dto.Reply.Should().Contain("1 phòng");
        dto.ReplySource.Should().Be("rule");
        dto.SuggestedListings.Should().ContainSingle(l => l.Id == "room-2026-001");
        dto.Criteria.MaxRent.Should().Be(2_000_000m);
        dto.QuickPrompts.Should().ContainSingle();
    }

    [Fact]
    public async Task SubmitFeedback_ValidatesEmailAndBody_BeforeSubmitting()
    {
        var vm = new SupportCenterViewModel(new MockSupportCenterService());
        vm.OpenDrawerCommand.Execute(null);
        vm.OpenFeedbackViewCommand.Execute(null);
        vm.IsFeedbackView.Should().BeTrue();

        vm.FeedbackEmail = "invalid-email";
        vm.FeedbackBody = "Quá ngắn";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);
        vm.HasFeedbackError.Should().BeTrue();
        vm.IsDrawerOpen.Should().BeTrue();

        vm.FeedbackEmail = "sinhvien@ictu.edu.vn";
        vm.FeedbackBody = "Mong bổ sung thêm lọc phòng có máy giặt gần cổng sau ICTU.";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);

        vm.HasFeedbackError.Should().BeFalse();
        vm.IsDrawerOpen.Should().BeFalse();
        vm.FeedbackEmail.Should().BeEmpty();
        vm.FeedbackBody.Should().BeEmpty();
        vm.HasToast.Should().BeTrue();
    }

    [Theory]
    [InlineData("abc@gmail")]
    [InlineData("abc@gmail.")]
    [InlineData("abc@.com")]
    public async Task SubmitFeedback_RejectsInvalidDomainAndTooLongInputs_BeforeCallingService(string invalidEmail)
    {
        var recorder = new RecordingSupportCenterService();
        var vm = new SupportCenterViewModel(recorder);
        vm.OpenDrawerCommand.Execute(null);
        vm.OpenFeedbackViewCommand.Execute(null);

        vm.FeedbackEmail = invalidEmail;
        vm.FeedbackBody = "Nội dung góp ý hợp lệ dài hơn 10 ký tự.";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);
        vm.HasFeedbackError.Should().BeTrue();
        recorder.SubmitFeedbackCallCount.Should().Be(0);

        // Email > 254 ký tự
        vm.FeedbackEmail = new string('a', 246) + "@ictu.edu";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);
        vm.HasFeedbackError.Should().BeTrue();
        recorder.SubmitFeedbackCallCount.Should().Be(0);

        // Nội dung > 2000 ký tự + đếm ký tự
        vm.FeedbackEmail = "sinhvien@ictu.edu.vn";
        vm.FeedbackBody = new string('x', 2001);
        vm.FeedbackLengthLabel.Should().Be("2001/2000");
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);
        vm.HasFeedbackError.Should().BeTrue();
        vm.FeedbackError.Should().Contain("2000");
        recorder.SubmitFeedbackCallCount.Should().Be(0);
    }

    [Theory]
    [InlineData(400, "Email không hợp lệ theo quy định máy chủ.")]
    [InlineData(429, "Bạn gửi quá nhiều góp ý, vui lòng thử lại sau ít phút.")]
    public async Task SubmitFeedback_Backend400Or429_DisplaysErrorAndKeepsInputOpen(int statusCode, string serverMessage)
    {
        var recorder = new RecordingSupportCenterService
        {
            FeedbackExceptionToThrow = new SupportFeedbackSubmissionException(statusCode, serverMessage)
        };
        var vm = new SupportCenterViewModel(recorder);
        vm.OpenDrawerCommand.Execute(null);
        vm.OpenFeedbackViewCommand.Execute(null);

        vm.FeedbackEmail = "sinhvien@ictu.edu.vn";
        vm.FeedbackBody = "Đề xuất hiển thị thêm bản đồ trạm xe buýt quanh cổng trường.";
        await vm.SubmitFeedbackCommand.ExecuteAsync(null);

        recorder.SubmitFeedbackCallCount.Should().Be(1);
        vm.HasFeedbackError.Should().BeTrue();
        vm.FeedbackError.Should().Be(serverMessage);
        vm.IsDrawerOpen.Should().BeTrue();
        vm.FeedbackEmail.Should().Be("sinhvien@ictu.edu.vn");
        vm.FeedbackBody.Should().Contain("xe buýt");
        vm.HasToast.Should().BeFalse();
    }

    [Fact]
    public async Task OpenDrawer_LoadsDynamicContacts_AndMatchesT15_2JsonContracts()
    {
        var recorder = new RecordingSupportCenterService
        {
            ContactsToReturn = new SupportContactInfoContract
            {
                Hotline = "1900 9999",
                HotlineHours = "07:30 – 22:00",
                Zalo = "0912.345.678",
                SupportEmail = "hotro@ictu.edu.vn",
                ReportListingPath = "/api/v1/listings/{listingId}/reports"
            }
        };

        var vm = new SupportCenterViewModel(recorder);
        vm.OpenDrawerCommand.Execute(null);
        await Task.Delay(50);

        vm.HotlineSubtitle.Should().Be("1900 9999 • 07:30 – 22:00");
        vm.ZaloSubtitle.Should().Be("0912.345.678 (Zalo / Hotline)");
        vm.SupportEmailDisplay.Should().Be("hotro@ictu.edu.vn");

        var feedbackReqJson = JsonSerializer.Serialize(new SupportFeedbackRequestContract
        {
            Email = "sinhvien@ictu.edu.vn",
            Content = "Cảm ơn nhóm 3 đã xây dựng ứng dụng tìm phòng."
        });
        using var reqDoc = JsonDocument.Parse(feedbackReqJson);
        reqDoc.RootElement.GetProperty("email").GetString().Should().Be("sinhvien@ictu.edu.vn");
        reqDoc.RootElement.GetProperty("content").GetString().Should().Contain("nhóm 3");
        reqDoc.RootElement.TryGetProperty("recipient", out _).Should().BeFalse();

        const string feedbackResJson = """
        {
          "ticketId": "fb-20261214-01",
          "message": "Cảm ơn bạn! Góp ý đã được gửi tới bộ phận hỗ trợ RoomToRentRadar.",
          "status": "Received",
          "createdAt": "2026-12-14T01:00:00+00:00"
        }
        """;
        var resDto = JsonSerializer.Deserialize<SupportFeedbackResponseContract>(feedbackResJson)!;
        resDto.TicketId.Should().Be("fb-20261214-01");
        resDto.Status.Should().Be("Received");

        const string faqJson = """
        [{"id":"faq-1","category":"An toàn","question":"Q?","answer":"A."}]
        """;
        var faqItems = JsonSerializer.Deserialize<List<SupportFaqItemContract>>(faqJson)!;
        faqItems.Should().ContainSingle(f => f.Category == "An toàn");

        const string contactsJson = """
        {
          "hotline": "1900 6868",
          "hotlineHours": "08:00 – 21:00",
          "zalo": "0984.112.999",
          "supportEmail": "roomtorentradar.g3@gmail.com",
          "reportListingPath": "/api/v1/listings/{listingId}/reports"
        }
        """;
        var contactsDto = JsonSerializer.Deserialize<SupportContactInfoContract>(contactsJson)!;
        contactsDto.ReportListingPath.Should().Be("/api/v1/listings/{listingId}/reports");
    }
}
