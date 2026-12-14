# REMEDIATION PLAN: PR #251 (`US14` / `T14.3` + `T14.4` — Chat UI, FCM Deep-Link & Tests)

> **User Story:** `US14` — *In-app chat with the landlord* (5 SP, team addition) · `US15` — *Switch the app language*  
> **Tasks:** `T14.3` (Chat UI polish, Android FCM & deep-link), `T14.4` (UC-17 unit/integration tests)  
> **Branch:** `feature/group2-US14-T14.3-T14.4-chat-ui-and-tests` (base `develop2`)  
> **Scope:** Khắc phục toàn bộ findings từ review PR #251 (**M1–M3**, **L1–L2**) tuân thủ chặt chẽ `AGENTS.md`, `.agents/GUARDRAILS.md`, `.agents/roles/*`, `docs/prd.md` (`US14`, `US15`), `docs/use-cases.md` (`UC-17`), `docs/business-analysis.md` (`BR-CHT-01..07`), `docs/ui-ux-spec.md` (`SCR-CHAT-01`, `SCR-CHAT-02`), `docs/adr/adr-009-in-app-chat.md`, và `docs/adr/adr-010-push-notifications-and-alerts.md`.

---

## 0. Ranh giới & Stop-and-Ask (`AGENTS.md §8`, `GUARDRAILS §1.2, §2`)

- Không thay đổi contract (`docs/api/openapi.yaml`, `docs/erd.md`, public DTOs), không sửa `*.csproj`, `RoomToRentRadar.slnx`, `AndroidManifest.xml`, hoặc `.github/workflows/*`.
- Ranh giới Role (`AGENTS.md §9`):
  - `@Lead`: Khóa kế hoạch tại `.agents/plans/US14_PR251_FIX_PLAN.md`, kiểm tra DoD.
  - `@QA`: Chỉ sửa test trong `RoomToRentRadarUnitTests/`.
  - `@Core`: Pure-C# client core (`Services/Chat/Core/`, `Services/Notifications/Core/`).
  - `@UI`: `PageModels/MessagesPageModel.cs`, `AppShell.xaml.cs`, `Resources/Strings/AppResources*.resx`.
  - `@Infra` / Android platform: `Platforms/Android/MainActivity.cs`.

---

## 1. Bảng ánh xạ Findings

| ID | Mức độ | File đích | Hướng xử lý | Rule / Doc |
|---|---|---|---|---|
| **M1** | Medium | `RoomToRentRadar/Platforms/Android/MainActivity.cs` | Gọi `FirebaseCloudMessagingImplementation.OnNewIntent(intent)` trong `OnCreate`/`OnNewIntent` (bọc `TryGetDefaultApp`), gán `FirebaseCloudMessagingImplementation.ChannelId = DefaultNotificationChannelId`, tránh điều hướng kép khi intent mang `IntentKeyFCMNotification`. | `US14 AC2`, `UC-17`, `ADR-010` |
| **M2** | Medium | `RoomToRentRadar/Services/Notifications/Core/PushDeepLinkMapper.cs`, `RoomToRentRadar/AppShell.xaml.cs` | Đọc và xóa `_pendingDeepLinkRoute` ngoài `if (hasValid)` và lọc qua `PushDeepLinkMapper.ResolvePendingRouteForSession(pendingRoute, hasValid)` (guest chỉ đi route công khai `room/detail`, hủy route cần đăng nhập thay vì giữ trong biến `static`). | `US14 AC2`, `US07`, `ADR-010`, `ui-ux-spec.md §1` |
| **M3** | Medium | `RoomToRentRadar/Services/Chat/Core/IChatUnreadState.cs`, `ChatUnreadState.cs`, `RoomToRentRadar/PageModels/MessagesPageModel.cs` | Bổ sung `TryGetUnread(string conversationId, out int unreadCount)` (khớp `US14_T14.3_MINI_SPEC.md#L35`), bỏ `GetUnread`, sync `_unread.Set` trong `LoadMoreAsync` (qua `TrackUnread`), và chỉ cập nhật `item.UnreadCount` trong `catch` của `LoadFirstPageAsync` khi `TryGetUnread` trả `true`. | `US14 AC3`, `BR-CHT-06`, `AGENTS.md §5.5` |
| **L1** | Low | `RoomToRentRadarUnitTests/PageModels/ChatConversationPageModelTests.cs` | Bổ sung assertion kiểm tra `vm.Items` (`MetaText` / `SeparatorText`) đổi EN→VI trong `SetCulture_LiveLanguageSwitch_RefreshesBannerRoleSubtitleAndTimeline`. | `US15 AC1`, `GUARDRAILS §1.5.5` |
| **L2** | Low | `RoomToRentRadar/Platforms/Android/MainActivity.cs`, `Resources/Strings/AppResources*.resx` | Đưa tên notification channel vào `AppResources*.resx` (`Notification_ChannelName`) thay cho chuỗi hard-code tiếng Anh. | `US15 AC3` |

---

## 2. Lộ trình TDD 4 Phase (`AGENTS.md §9`)

1. **Phase 0 (STUB):** Khóa plan này; thêm stub `IChatUnreadState.TryGetUnread` / `ChatUnreadState.TryGetUnread` và `PushDeepLinkMapper.ResolvePendingRouteForSession`; build API + MAUI Android = `0` errors.
2. **Phase 1 (RED):** Thêm unit tests vào `ChatUnreadStateTests.cs`, `MessagesPageModelTests.cs`, `PushDeepLinkMapperTests.cs`, `ChatConversationPageModelTests.cs`, `LocalizedStringsTests.cs`; xác nhận compile 0 errors và test mới FAIL.
3. **Phase 2 (GREEN):** Triển khai `ChatUnreadState.TryGetUnread` (bỏ `GetUnread`), `MessagesPageModel.TrackUnread` + `TryGetUnread`, `PushDeepLinkMapper.ResolvePendingRouteForSession`, `AppShell.xaml.cs`, `MainActivity.cs`, `AppResources*.resx`; chạy `dotnet test` = 100% pass.
4. **Phase 3 (REFACTOR & Verify):** Kiểm tra Release build API & Android MAUI (0 errors, 0 warnings), full `dotnet test`, checklist `GUARDRAILS §3`, commit từng phase đúng chuẩn và push nhánh.
