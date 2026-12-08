# CLAUDE.md — RoomToRentRadar (Group 5 - ICTU)

Hướng dẫn làm việc nhanh cho **AI Agent** (Claude Code, Antigravity, Cursor, Copilot) và **thành viên nhóm 5** khi phát triển, kiểm thử và viết tài liệu cho dự án **RoomToRentRadar**.

---

## 1. Nguồn tài liệu chính (Single Source of Truth)

| Tài liệu | Mục đích | Đường dẫn |
|---|---|---|
| **Sprint 1 Backlog** | Nguồn chuẩn về **User Story (US01–US13)**, **Acceptance Criteria (AC)**, **26 Tasks (T01.1–T13.2)**, phân công và ước lượng giờ | [`docs/sprint-1-backlog.md`](docs/sprint-1-backlog.md) |
| **Đặc tả yêu cầu (SRS & Use Cases)** | Phân tích tác nhân, Use Cases, Business Rules, API/Domain Contracts, SQLite Schema, NFRs và đối chiếu code thực tế | [`docs/srs.md`](docs/srs.md) |
| **Kế hoạch & Kịch bản kiểm thử** | Chiến lược test, dữ liệu mẫu ICTU, ma trận truy vết và Test Cases chi tiết theo từng AC | [`docs/test-plan.md`](docs/test-plan.md) |
| **Mục lục tài liệu** | Tổng quan bộ tài liệu và ma trận đối chiếu nhanh | [`docs/README.md`](docs/README.md) |
| **Quy tắc AI Agent & Git** | Phân quyền Role (`@architect`, `@developer`, `@qa-tester`, `@code-reviewer`), vùng khóa và quy tắc nhánh | [`AGENTS.md`](AGENTS.md) |
| **Task Routing & Git Branching** | Ánh xạ chi tiết 26 Task (`T01.1`–`T13.2`) tới từng file và chữ ký interface | [`.agent/skills/scrum-task-routing-and-git-branching/SKILL.md`](.agent/skills/scrum-task-routing-and-git-branching/SKILL.md) |

> **Quy tắc bất biến về Acceptance Criteria:** Toàn bộ nội dung AC trong `docs/sprint-1-backlog.md` giữ nguyên văn tiếng Anh theo file kế hoạch *06. Project Plan - Group 5 (Updated).xlsx* để tránh sai lệch ngữ nghĩa khi kiểm thử và nghiệm thu.

---

## 2. Thông tin nhóm & Sản phẩm

- **Sản phẩm:** `.NET MAUI` app (Android & Windows, `.NET 10`) + `ASP.NET Core Web API` + `SQLite`
- **Khu vực mục tiêu:** Đại học CNTT & TT Thái Nguyên — ICTU (`21.5850, 105.8064`, Quyết Thắng, TP. Thái Nguyên)
- **Thời gian Sprint 1:** 10 ngày làm việc (`23/11/2026 – 04/12/2026`), NET capacity `120 giờ`
- **Thành viên:**
  - **Vũ Huy Lượng** — Product Owner
  - **Nguyễn Đăng Quang** (`@quangtldc0301`) — Developer, Tech Lead, **Scrum Master** (tiếp nhận vai trò Scrum Master từ khi Nguyễn Văn Đức rời nhóm)
  - **Lâm Minh Hiếu** — Developer
  - **Phạm Thị Thùy** — Developer
  - **Liễu Hải Nam** — Developer

> **Lưu ý đồng bộ tài liệu:** `AGENTS.md` và `.agent/roles/ROLES.md` được khởi tạo trước khi có cập nhật nhân sự nên vẫn còn nhắc `@Duc-Nguyen-Github`. Khi cần duyệt PR hoặc xác nhận kiến trúc hiện tại, liên hệ **Nguyễn Đăng Quang** (`@quangtldc0301`) và **Vũ Huy Lượng** (PO).

---

## 3. Kiến trúc 3 tầng & Vùng khóa (Locked Zones)

```text
RoomToRentRadar-group-5/
├── RoomToRentRadar.Core/            # [LOCKED] Domain Models, Abstractions (Interfaces), Constants, ComparisonBasketService
├── RoomToRentRadar.Infrastructure/  # Persistence (LOCKED), Fakes (InMemory*), Repositories & Services (Task-scoped)
├── RoomToRentRadar.Api/             # Minimal API Endpoints (Program.cs LOCKED; Endpoints/<Feature>Endpoints.cs Task-scoped)
├── RoomToRentRadar/                 # .NET MAUI App (MauiProgram.cs LOCKED; Features/<Feature>/ Task-scoped)
├── RoomToRentRadarUnitTests/        # NUnit Contract & Unit Tests (ArchitectureAndContractsTests.cs)
└── RoomToRentRadarUIAppiumTests/    # UI Automation Tests (Appium)
```

- **Dependency Inversion (DIP):** `PageModel` chỉ inject Interface từ `RoomToRentRadar.Core/Abstractions/*` qua constructor. Không dùng Service Locator (`IServiceProvider.GetService`).
- **Fallback In-Memory (`TryAddSingleton`):** `InfrastructureModule.AddRentalInfrastructure()` đăng ký sẵn các bản `InMemory*` dùng dữ liệu `IctuSeedData` (3 user, 7 phòng trọ, 2 phiên bản nội quy, 1 báo cáo) để UI chạy được ngay cả khi nhánh Backend chưa merge.
- **Tách phần đăng ký DI & Route:** Mỗi tính năng tự đăng ký trong `RoomToRentRadar/Features/<Feature>/<Feature>FeatureModule.cs`, không sửa `MauiProgram.cs`.

---

## 4. Quy tắc Git & Kiểm tra trước khi hoàn tất Task

1. **Nhánh tích hợp chính là `group-5`**, tuyệt đối **không** commit hoặc mở PR vào `main`.
2. Mỗi task làm trên nhánh riêng: `feature/group-5/<TaskID>-<short-name>` (ví dụ: `feature/group-5/T03.2-room-detail`).
3. Trước khi báo hoàn tất hoặc push, chạy pre-flight check:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts/preflight.ps1 -FullMauiBuild
   ```
4. Chạy nhanh bộ Unit/Contract Test:
   ```powershell
   dotnet test RoomToRentRadarUnitTests/RoomToRentRadarUnitTests.csproj
   ```
5. Không sử dụng `.Result` hoặc `.Wait()` trong `Features/` hoặc `Repositories/` (tránh deadlock UI thread trên MAUI).

---

## 5. Tài khoản & Dữ liệu mẫu mặc định (`IctuSeedData`)

| Vai trò | Email | Mật khẩu (Seed) | Ghi chú kiểm thử |
|---|---|---|---|
| **Student** | `student@ictu.edu.vn` | `123456` | Mặc định có 2 phòng yêu thích (`Id = 1, 2`) trong `InMemoryFavoriteRepository` |
| **Landlord** | `landlord@ictu.edu.vn` | `123456` | Chủ trọ của các phòng seed (`LandlordId = 2`) |
| **Admin** | `admin@ictu.edu.vn` | `123456` | Ban Quản Lý Nội Trú ICTU |

- **7 phòng mẫu:**
  - Phòng `1–5`: `Available` & `IsVerified = true`
  - Phòng `6`: `Unavailable` (`[ĐÃ CHO THUÊ]`) — phục vụ kiểm thử **US03 AC3** (hiển thị hết phòng & gợi ý phòng tương tự)
  - Phòng `7`: `PendingReview` & `IsVerified = false` (`[CHỜ DUYỆT]`) — phục vụ kiểm thử **US09 AC2** (ẩn khỏi danh sách công khai cho đến khi Admin duyệt)
