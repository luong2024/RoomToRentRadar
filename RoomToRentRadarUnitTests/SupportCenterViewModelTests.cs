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
            => Task.FromResult(new SupportFeedbackResponseContract { TicketId = "FB-1", Message = "OK" });

        public Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SupportFaqItemContract>>([]);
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
}
