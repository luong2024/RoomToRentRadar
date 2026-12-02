# REMEDIATION PLAN: PR #228 (`US07` / `T07.2` + `T07.3*` — Push Notifications & Inbox)

> **User Story:** `US07` — *Alerts for new rooms matching a saved search* (5 SP)  
> **Tasks:** `T07.2` (Backend + `Client.Adapters`), `T07.3*` (MAUI UI `SCR-NOTI-01` + push wiring)  
> **Branch:** `feature/group2-US07-T07.2-T07.3-push-notifications` (HEAD `2ce615bd`, base `develop2` @ `a9443aee`)  
> **Scope:** Khắc phục toàn bộ findings từ review PR #228 (**H1–H3**, **M1**, **L1–L4**) tuân thủ chặt chẽ `AGENTS.md`, `.agents/GUARDRAILS.md`, `.agents/roles/*`, `docs/prd.md` (`US07`, `NFR-04`), `docs/use-cases.md` (`UC-07 A2`, `UC-08`, `UC-09`), `docs/business-analysis.md` (`BR-ALR-01..06`, `BR-I18N-04`), `docs/erd.md` (§4.11–4.13), `docs/api/openapi.yaml`, `docs/adr/adr-010-push-notifications-and-alerts.md`, và `docs/ui-ux-spec.md` (`SCR-NOTI-01`).

---

## 0. Ranh giới & Stop-and-Ask (`AGENTS.md §8`, `GUARDRAILS §1.2, §2`)

- **Không kích hoạt Stop-and-Ask cho phần fix code nội bộ:** Không thêm NuGet package, không sửa `*.csproj` / `RoomToRentRadar.slnx` / `AndroidManifest.xml` / `.github/workflows/*`, không đổi DTO công khai hay `docs/api/openapi.yaml` / `docs/erd.md`.
- **Cần người dùng/SM xác nhận phối hợp trước khi merge (`AGENTS.md §7–§8`):**
  1. Thứ tự merge giữa PR #228 và PR #217 (`US14/T14.1` — cùng chạm `IPushNotificationPort.cs`, `Program.cs`, 3 file `DependencyInjection.cs`, `SqliteMigratorTests.cs`, và cùng số migration `0008`).
  2. Giới hạn đã biết `MauiPushTokenProvider.GetTokenAsync` trả `null` theo `ADR-010` (không thêm `Plugin.Firebase.CloudMessaging` hay `google-services.json` trong PR này trừ khi người dùng duyệt).
- **Ranh giới Role (`AGENTS.md §9`, `.agents/roles/*`):**
  - `@Lead`: Khóa kế hoạch tại `.agents/plans/US07_PR228_FIX_PLAN.md`, điều phối phase, kiểm tra DoD.
  - `@QA`: Chỉ sửa test trong `RoomToRentRadarUnitTests/` (tuyệt đối không chạm production code).
  - `@Core`: Chỉ sửa `RoomToRentRadar.Application/` (và pure-C# client core `RoomToRentRadar/Services/Notifications/Core/` nếu thuộc domain/coordinator).
  - `@Infra`: Chỉ sửa `RoomToRentRadar.Api/` và `RoomToRentRadar.Datastore.Sqlite/`.
  - `@UI`: Chỉ sửa `RoomToRentRadar/PageModels/` và `RoomToRentRadar/Services/Navigation/Core/` (tuân thủ `ui-ux-spec.md`, không đụng layout/token sai quy chuẩn).

---

## 1. Bảng ánh xạ Findings cần xử lý

| ID | Mức độ | Tóm tắt vấn đề | File đích | Rule / Doc | Role |
|---|---|---|---|---|---|
| **H1** | High | Trùng khai báo `_timeProvider` (`CS0102`) ở `AlertMatcherService.cs#L18-L19` làm gãy build API, Unit Tests và CI | `RoomToRentRadar.Api/BackgroundJobs/AlertMatcherService.cs` | `AGENTS.md §1, §10, §11`, `GUARDRAILS §1.1` | `@Infra` |
| **H2** | High | Commit `2ce615bd` hoàn nguyên xử lý bất đồng bộ (`DispatchRoomMatch`, `_concurrencyGate`, `_inFlightRooms`, `_activeTasks`) khỏi `AlertMatcherService.cs` | `RoomToRentRadar.Api/BackgroundJobs/AlertMatcherService.cs` | `US07 AC2`, `NFR-04`, `BR-ALR-03`, `UC-09 E1` | `@Infra` |
| **H3** | High | Commit `2ce615bd` xóa phần gán `LastPermissionDenied` khỏi `PushRegistrationCoordinator.SetPushEnabledAsync` | `RoomToRentRadar/Services/Notifications/Core/PushRegistrationCoordinator.cs` | `UC-07 A2`, `ADR-010`, `US07 AC1` | `@Core` |
| **M1** | Medium | `MatchListingAlertsUseCase` gọi `DeleteByPushTokensAsync` & `UpdateWasPushedAsync` trong `Parallel.ForEachAsync` và `AlertMatcherService` chạy nhiều room đồng thời trên shared `SqliteConnection` (`OwnsSharedConnection`) không qua gate | `RoomToRentRadar.Datastore.Sqlite/Context/SqliteSharedConnectionGate.cs` (mới, internal), `SqliteAlertLogRepository.cs`, `SqliteDeviceRegistrationRepository.cs`, `SqliteNotificationRepository.cs`, `SqliteAlertMatchingReadRepository.cs`, `MatchListingAlertsUseCase.cs` | `GUARDRAILS §1.5.2`, `BR-ALR-06` | `@Infra`, `@Core` |
| **L1** | Low | Dùng `Assert.ThatAsync` thay vì `await Assert.ThrowsAsync<T>` | `NotificationUseCasesTests.cs`, `AlertMatchingUseCasesTests.cs`, `HttpNotificationGatewayTests.cs` | `AGENTS.md §6`, `GUARDRAILS §1.5.5` | `@QA` |
| **L2** | Low (N/A) | Entry `[AppRoutes.Notifications]` trong `PlaceholderCatalog.cs#L25` là **by design** (`PlaceholderCatalogTests.cs#L29` assert đủ 14 entries; `ReplacedRoutes` thực hiện swap sang `NotificationsPage`) | — (không sửa) | `PlaceholderCatalogTests.cs` | `@Lead` |
| **L3** | Low | `NotificationsPageModel.AppendPage` dựng lại toàn bộ `Groups` khi `LoadMoreAsync` (dễ mất vị trí cuộn) | `RoomToRentRadar/PageModels/NotificationsPageModel.cs`, `NotificationsPageModelTests.cs` | `docs/ui-ux-spec.md` (`SCR-NOTI-01`) | `@UI`, `@QA` |
| **L4** | Low | Chứng cứ chạy thật + screenshot emulator & phối hợp xung đột PR #217, #229, #224 | Mô tả PR #228, `git rebase develop2` (khi PR liên quan merge) | `AGENTS.md §7, §10` | `@Lead` / User |

---

## 2. Thiết kế kỹ thuật chi tiết (Không thay đổi Contract công khai)

1. **`AlertMatcherService.cs` (`H1`, `H2` — `@Infra`):**
   - Khôi phục đúng phần điều phối song song có giới hạn từ commit `7078a854`: `MaxConcurrentRooms = 8`, `_concurrencyGate`, `_inFlightRooms`, `_activeTasks`, `DispatchRoomMatch`, `ProcessRoomMatchAsync`, và chờ `_activeTasks` khi shutdown.
   - Giữ đúng **1** field `private readonly TimeProvider _timeProvider;` và xử lý `IDisposable` an toàn (`override void Dispose()` giải phóng `_concurrencyGate` sau `base.Dispose()`).

2. **`PushRegistrationCoordinator.cs` (`H3` — `@Core`):**
   - Khôi phục logic từ commit `55b8d5c8` trong `SetPushEnabledAsync`:
     - Đặt `LastPermissionDenied = false;` ở đầu cả hai nhánh `enabled == true` và `enabled == false`.
     - Khi cần xin quyền OS (`!await _permissionService.IsGrantedAsync()`), đọc `var granted = await _permissionService.RequestAsync().ConfigureAwait(false);` và gán `LastPermissionDenied = !granted;`.

3. **An toàn đồng thời SQLite (`M1` — `@Infra` + `@Core`):**
   - **Tầng `Datastore.Sqlite` (`@Infra`):** Tách `ReserveGates` hiện chỉ nằm riêng ở `SqliteAlertLogRepository` thành helper dùng chung `internal static class SqliteSharedConnectionGate` (dựa trên `ConditionalWeakTable<SqliteDbContext, SemaphoreSlim>`). Khi `dbContext.OwnsSharedConnection` là `true` (hoặc trên thao tác write cần serialize như `TryReserveAsync`, `UpdateWasPushedAsync`, `DeleteByPushTokensAsync`, `UpsertAsync`, `DeleteOwnedAsync`, `AddAsync`, `MarkReadAsync` và các truy vấn đọc chia sẻ kết nối in-memory), đồng bộ hóa qua gate này để không bao giờ hai lệnh chạy song song trên cùng `SqliteConnection`.
   - **Tầng `Application` (`@Core`):** Trong `MatchListingAlertsUseCase.ExecuteAsync`, gom các `InvalidTokens` và cặp `(SavedSearchId, RoomId)` gửi push thất bại từ `Parallel.ForEachAsync` (kể cả khi bị hủy `OperationCanceledException` trong `finally`) để gọi `DeleteByPushTokensAsync` (1 batch duy nhất) và `UpdateWasPushedAsync` tuần tự sau khi xong vòng song song, tránh spam N lời gọi DB đồng thời.

4. **Chất lượng UI & Test (`L1`, `L2`, `L3` — `@UI`, `@QA`):**
   - `NotificationsPageModel.cs`: Thêm helper cập nhật tăng dần vào `Groups` (`Today` / `Earlier`) khi `LoadMoreAsync` (chỉ `RebuildGroups()` khi load trang 1 / refresh), giữ nguyên instance `NotificationGroup` đang hiển thị để không làm giật danh sách khi cuộn.
   - `PlaceholderCatalog.cs`: Giữ nguyên `[AppRoutes.Notifications]` vì `PlaceholderCatalogTests.cs#L29` yêu cầu đủ 14 entries (`12 detail routes + 2 tabs`); `ReplacedRoutes` thực hiện swap sang `NotificationsPage`.
   - `RoomToRentRadarUnitTests`: Thay `Assert.ThatAsync(..., Throws...)` bằng `Assert.ThrowsAsync<T>(async () => await ...)`.

---

## 3. Trình tự thực hiện theo TDD (`AGENTS.md §9`)

### Phase 0 — Chuẩn bị & Khóa spec (`@Lead`)
- Xác nhận kế hoạch này tại `.agents/plans/US07_PR228_FIX_PLAN.md`.
- Xác nhận chưa chạm tới DTO/OpenAPI/ERD hoặc file `.csproj`.

### Phase 1 — RED Tests (`@QA` — chỉ sửa `RoomToRentRadarUnitTests/`)
1. **Kiểm tra lại các test hiện đang gãy (`H1`, `H2`, `H3`):**
   - `AlertMatcherServiceTests.ExecuteAsync_SlowRoomDoesNotBlockNextPublishedEvent` & `ExecuteAsync_DuplicateInFlightRoom_DeduplicatesConcurrentDispatch` (hiện không biên dịch được và sẽ fail nếu không khôi phục `7078a854`).
   - `PushRegistrationCoordinatorTests.SetPushEnabledAsync_WhenPermissionDenied_SetsLastPermissionDeniedTrue` (hiện fail logic vì `LastPermissionDenied` không được gán).
2. **Bổ sung test RED cho `M1` & `L3` & chuẩn hóa `L1`:**
   - Trong `SqliteNotificationRepositoriesTests.cs`: thêm test thực thi đồng thời `Task.WhenAll` kết hợp `UpdateWasPushedAsync`, `DeleteByPushTokensAsync`, `AddAsync` và `TryReserveAsync` trên cùng in-memory `SqliteDbContext` (`OwnsSharedConnection == true`) — xác nhận không ném exception concurrency/SQLite.
   - Trong `AlertMatchingUseCasesTests.cs`: thêm test nhiều `SavedSearch` cùng khớp 1 phòng gặp invalid token hoặc transient failure — xác nhận `DeleteByPushTokensAsync` được gom batch và `UpdateWasPushedAsync` được gọi đủ cho mọi reservation thất bại.
   - Trong `NotificationsPageModelTests.cs`: thêm test `LoadMoreAsync` khi trang 2 thêm item vào nhóm `Today` / `Earlier` hiện có **giữ nguyên reference** của `NotificationGroup` đã tồn tại (không reset toàn bộ collection nếu nhóm đã có).
   - Chuyển `Assert.ThatAsync` sang `await Assert.ThrowsAsync<T>` trong `NotificationUseCasesTests.cs`, `AlertMatchingUseCasesTests.cs`, `HttpNotificationGatewayTests.cs` (`L1`).

### Phase 2 — GREEN Implementation (`@Infra` → `@Core` → `@UI`)
1. **`@Infra`:**
   - Sửa `RoomToRentRadar.Api/BackgroundJobs/AlertMatcherService.cs` (`H1`, `H2`).
   - Thêm `SqliteSharedConnectionGate.cs` và áp dụng cho `SqliteAlertLogRepository.cs`, `SqliteDeviceRegistrationRepository.cs`, `SqliteNotificationRepository.cs`, `SqliteAlertMatchingReadRepository.cs` (`M1`).
2. **`@Core`:**
   - Sửa `RoomToRentRadar/Services/Notifications/Core/PushRegistrationCoordinator.cs` (`H3`).
   - Cập nhật `RoomToRentRadar.Application/UseCases/Alerts/MatchListingAlertsUseCase.cs` để gom batch invalid tokens và downgrade `WasPushed` tuần tự sau `Parallel.ForEachAsync` (`M1`).
3. **`@UI`:**
   - Cập nhật incremental group append trong `RoomToRentRadar/PageModels/NotificationsPageModel.cs` (`L3`).
   - Giữ nguyên `RoomToRentRadar/Services/Navigation/Core/PlaceholderCatalog.cs` (`L2` by design).

### Phase 3 — Verification & PR Readiness (`@QA` + `@Lead`)
1. **Build & Test (`AGENTS.md §11`):**
   ```powershell
   dotnet build RoomToRentRadar.Api/RoomToRentRadar.Api.csproj --configuration Release
   dotnet build RoomToRentRadar/RoomToRentRadar.csproj -f net10.0-android
   dotnet test  RoomToRentRadarUnitTests/RoomToRentRadarUnitTests.csproj
   ```
   Yêu cầu: **0 errors, 0 warnings, 100% tests pass** (không relax/skip test).
2. **Runtime Smoke Test (`AGENTS.md §10`):**
   - Chạy API local (`dotnet run --project RoomToRentRadar.Api --launch-profile http`).
   - Xác minh bằng `curl`/HTTP request: `PUT /api/me/devices/{id}` (`204`), `GET /api/me/notifications` (`200`), `POST /api/me/notifications/read` (`204` & `400`), `DELETE /api/me/devices/{id}` (`204`).
   - Chạy app trên Android emulator (hoặc chụp screenshot `SCR-NOTI-01` EN/VI + badge trên `Explore`/`Account`) để bổ sung evidence vào PR #228.
3. **Commit & Cập nhật PR (`AGENTS.md §7`):**
   - Commit tách rõ theo Conventional Commits (`test(...)`, `fix(...)`), summary tiếng Anh ≤ 20 từ, **không** `Co-Authored-By` hay AI attribution; kiểm tra không sót file cấm (`*.db`, `google-services.json`, `bin/`, `obj/`).
   - Cập nhật mô tả PR #228 bằng tiếng Việt (mở đầu ≤ 70 từ, tổng ≤ 250 từ) với số liệu test/build thực tế của HEAD mới và screenshot UI.
   - Đợi xác nhận thứ tự merge với PR #217, #229, #224 để rebase `develop2` sạch trước khi merge.

---

## 4. Đợt khắc phục bổ sung sau review PR #228 (HEAD `d732bd10`)

- **M1 (`@QA`):** Đổi `Assert.Multiple(async () => ...)` (`async void`) ở `RoomToRentRadarUnitTests/Infrastructure/SqliteNotificationRepositoriesTests.cs#L290` sang `await Assert.MultipleAsync(async () => ...)`.
- **M2 (`@Lead` / User):** Cập nhật lại số lượng unit test thực tế trong mô tả PR #228 và bổ sung ảnh chụp UI `SCR-NOTI-01` / `Explore` / `Account` trên Android emulator.
- **L2 (`@Core`, `@QA`):** `MatchListingAlertsUseCase.cs#L139` tạo `Notification.Id` bằng `Guid.NewGuid().ToString("N")` (32 hex) theo `docs/erd.md §1`.
- **L3 (`@Core`, `@QA`):** `MatchListingAlertsUseCase.cs#L165-L202` hạ `WasPushed = false` cho mọi mục `pendingPushes` chưa đẩy thành công khi `Parallel.ForEachAsync` bị hủy (`OperationCanceledException`), kể cả mục chưa kịp vào delegate.
- **L4 (`@UI`):** `RoomToRentRadar/Pages/NotificationsPage.xaml#L52-L67` thêm `SemanticProperties.Description="{Binding MarkAllReadText}"` trên nút *Mark all as read*.
- **Q1 (`@Core`, `@UI`):** Bỏ `.ConfigureAwait(false)` trong `NotificationBadgeService.RefreshUnreadCountAsync` và đưa `_notificationBadgeService?.Clear()` vào trong `MainThread.BeginInvokeOnMainThread` tại `AppShell.OnSessionEnded` để `UnreadCountChanged` giữ ngữ cảnh UI thread.
