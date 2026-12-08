# Kế Hoạch & Kịch Bản Kiểm Thử Sprint 1 — RoomToRentRadar (Group 5)

> **Phạm vi:** 13 User Stories (`US01` – `US13`), 45 Acceptance Criteria  
> **Nguồn chuẩn:** [`docs/sprint-1-backlog.md`](sprint-1-backlog.md) và [`docs/srs.md`](srs.md)  
> **Đối chiếu test hiện có:** `RoomToRentRadarUnitTests/ArchitectureAndContractsTests.cs`, `RoomToRentRadarUIAppiumTests/UnitTest1.cs`

---

## 1. Chiến Lược Kiểm Thử & Cổng Chất Lượng (Quality Gates)

| Tầng kiểm thử | Project / Công cụ | Phạm vi & Mục tiêu | Tình trạng hiện tại |
|---|---|---|---|
| **Static & Governance Gate** | `scripts/preflight.ps1`, `.github/workflows/ci-group-5.yml` | Chặn PR vào `main`, kiểm tra vùng khóa `@architect`, quét `.Result` / `.Wait()` và `IServiceProvider.GetService<` | Đã cấu hình |
| **Contract & Unit Tests** | `RoomToRentRadarUnitTests` (NUnit, timeout `[CancelAfter(5000)]`) | Kiểm thử khởi tạo SQLite đồng thời (`SemaphoreSlim`), hợp đồng `IAuthService`, `IRoomListingRepository`, `IFavoriteRepository`, `ISavedSearchAlertRepository`, `IHouseRuleRepository`, `IListingReportRepository`, `ComparisonBasketService` | 5 test chính trong `ArchitectureAndContractsTests.cs` |
| **API Integration Tests** | `RoomToRentRadar.Api` + `WebApplicationFactory` / HTTP | Kiểm thử các endpoint `/api/health`, `/api/house-rules`, và các endpoint sẽ mở khóa (`auth`, `rooms`, `favorites`, `alerts`, `reports`) | Mới có `/api/health` và `/api/house-rules` |
| **UI Automation Tests** | `RoomToRentRadarUIAppiumTests` (Appium) | Kiểm thử luồng giao diện MAUI trên Windows/Android | Mới có file khung `UnitTest1.cs` |

### Lệnh chạy kiểm thử chuẩn
```powershell
# Chạy unit & contract tests (có phát hiện treo 30s)
dotnet test RoomToRentRadarUnitTests/RoomToRentRadarUnitTests.csproj --nologo --blame-hang-timeout 30s

# Chạy toàn bộ preflight (bao gồm build MAUI Windows/Android)
powershell -ExecutionPolicy Bypass -File scripts/preflight.ps1 -FullMauiBuild
```

---

## 2. Dữ Liệu Kiểm Thử Chuẩn (`IctuSeedData`)

1. **Tài khoản mẫu (`UserAccount`):**
   - Student: `student@ictu.edu.vn` / `123456` (`Id = 1`, `Role = Student`)
   - Landlord: `landlord@ictu.edu.vn` / `123456` (`Id = 2`, `Role = Landlord`)
   - Admin: `admin@ictu.edu.vn` / `123456` (`Id = 3`, `Role = Admin`)
2. **Phòng mẫu (`RoomListing`):**
   - **Phòng 1–5:** `Status = Available`, `IsVerified = true`, mỗi phòng có 8 ảnh trong `PhotosJson` và `Panorama360Url`.
   - **Phòng 6:** `Status = Unavailable`, `IsVerified = true`, `Ward = Quyết Thắng`, `MonthlyRent = 1400000` — dùng cho **US03 AC3**.
   - **Phòng 7:** `Status = PendingReview`, `IsVerified = false` — dùng cho **US09 AC2** và **US02 AC4** (không được xuất hiện ở danh sách công khai).
3. **Dữ liệu liên quan:** 2 phiên bản nội quy cho Phòng 1 (`HouseRuleVersion`), 2 phòng yêu thích mặc định của User 1 (`Id = 1, 2` trong `InMemoryFavoriteRepository`), 1 cảnh báo mẫu (`Id = 1`), 1 báo cáo chờ duyệt (`RoomId = 6`).

---

## 3. Ma Trận Truy Vết & Kịch Bản Kiểm Thử Chi Tiết (`US01` – `US13`)

> Quy ước cột **Tình trạng Auto**:  
> - `Đã có (Unit/Contract)`: Đã có test case tự động trong `ArchitectureAndContractsTests.cs`.  
> - `Chưa có`: Cần viết thêm Unit / API / Appium UI test khi hoàn thiện task tương ứng.

### US01 — Đăng ký & Đăng nhập (`T01.1`, `T01.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US01-01` | AC1 | Ở màn hình Register | Nhập email sai định dạng (vd `abc@`) hoặc mật khẩu `< 6` ký tự | Từ chối gửi, hiển thị thông báo lỗi validation rõ ràng | UI / API | Chưa có |
| `TC-US01-02` | AC1, AC4 | Tài khoản `student@ictu.edu.vn` đã tồn tại | Gọi `RegisterAsync` với email trùng | Trả về `null` / HTTP `409` và thông báo email đã tồn tại | Contract / API | Đã có (Unit/Contract) |
| `TC-US01-03` | AC2 | Đăng nhập đúng `student@ictu.edu.vn` / `123456` | Gọi `POST /api/auth/login` | Trả về JWT token chứa claim `UserId` và `Role = Student` | API | Chưa có (JWT) / Đã có (`IAuthService`) |
| `TC-US01-04` | AC3 | Đăng nhập thành công trên MAUI | Kiểm tra `SecureStorage` và gọi API cần xác thực | Token được lưu an toàn và tự gắn header `Authorization: Bearer ...` | UI / Client | Chưa có |
| `TC-US01-05` | AC4 | Nhập sai mật khẩu `wrong-pass` | Gọi `LoginAsync` hoặc nhấn Đăng nhập | Đăng nhập thất bại (`IsSignedIn == false`), hiển thị thông báo thân thiện | Contract / UI | Đã có (Unit/Contract) |

### US02 — Xem danh sách phòng (`T02.1`, `T02.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US02-01` | AC1, AC4 | Seed có phòng 1–5 (`Available` + `Verified`), 6 (`Unavailable`), 7 (`PendingReview`) | Gọi `ListVerifiedRoomsAsync(0, 20, "DistanceAsc")` | Chỉ trả về phòng `Available && IsVerified == true` (loại bỏ phòng 6, 7), sắp xếp `DistanceToCampusKm` tăng dần | Contract / API | Đã có (Unit/Contract) |
| `TC-US02-02` | AC2 | Mở danh sách phòng trên MAUI | Quan sát mỗi thẻ phòng | Hiển thị đủ: tiêu đề, giá thuê/tháng, diện tích, khoảng cách ICTU, huy hiệu xác minh | UI | Chưa có |
| `TC-US02-03` | AC3 | Database có 500 bản ghi phòng hợp lệ | Gọi `ListVerifiedRoomsAsync` / tải danh sách lần đầu | Thời gian tải và hiển thị $\le 2.0$ giây | Performance | Chưa có |

### US03 — Xem chi tiết phòng (`T03.1`, `T03.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US03-01` | AC1, AC2 | Mở phòng `Id = 1` | Điều hướng tới `room-detail?roomId=1` | Hiện đủ mô tả, giá, cọc, diện tích, loại phòng, tiện ích, địa chỉ, chủ trọ, nội quy, `Status`, `UpdatedAt` | UI / API | Chưa có (UI hiện có trên nhánh) |
| `TC-US03-02` | AC3 | Phòng `Id = 6` có `Status = Unavailable` | Mở chi tiết phòng #6 / gọi `GetSimilarRoomsAsync` | Hiển thị thông báo hết phòng và gợi ý tối đa 3 phòng `Available && IsVerified` cùng khu vực/tầm giá (không gồm #6) | Contract / UI | Đã có (Contract) / Chưa có (UI) |
| `TC-US03-03` | AC4 | Người dùng ở chế độ Guest (`IsSignedIn == false`) | Mở chi tiết phòng #1 | SĐT chủ trọ hiển thị dạng che (`0912 *** 444`) | UI / Unit | Chưa có |
| `TC-US03-04` | AC4 | Người dùng đã đăng nhập (`IsSignedIn == true`) | Mở chi tiết phòng #1 | SĐT chủ trọ hiển thị đầy đủ (`0912333444`) | UI / Unit | Chưa có |

### US04 — Thư viện ảnh & Ảnh 360° (`T04.1`, `T04.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US04-01` | AC1 | Phòng #1 có 8 ảnh trong `PhotosJson` | Mở thư viện ảnh (`room-gallery-360`) | Hiển thị và cuộn được tối thiểu 8 ảnh | UI / API | Chưa có |
| `TC-US04-02` | AC2 | Phòng có `Panorama360Url` hợp lệ | Chọn chế độ xem 360° | Mở trình xem 360° tương tác xoay/kéo được | UI | Chưa có |
| `TC-US04-03` | AC3 | Danh sách nhiều ảnh mạng | Tải lại thư viện ảnh lần 2 | Ảnh được cache và tải lũy tiến không giật UI | UI / Perf | Chưa có |
| `TC-US04-04` | AC4 | Phòng có `PhotosJson = "[]"` và không có `ThumbnailUrl` | Mở chi tiết / thư viện ảnh | Hiển thị ảnh giữ chỗ (placeholder) | UI | Chưa có |

### US05 — Tìm phòng theo bộ lọc (`T05.1`, `T05.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US05-01` | AC1, AC2 | Danh sách phòng đa dạng giá, diện tích, loại, khoảng cách | Lọc `MaxPrice = 1,600,000`, `MaxDistanceKm = 1.0`, `RoomType = "Phòng khép kín"` | Kết quả khớp cả 3 điều kiện; phản hồi $\le 1.5$ giây | Contract / API / Perf | Đã có (Contract) |
| `TC-US05-02` | AC3 | Áp dụng 3 bộ lọc trên UI | Quan sát thanh trạng thái bộ lọc | Luôn thấy số lượng kết quả và `ActiveFilterCount = 3` / nhãn bộ lọc đang bật | Contract / UI | Đã có (`ActiveFilterCount`) / Chưa có (UI) |
| `TC-US05-03` | AC4 | Đang có bộ lọc kích hoạt | Nhấn "Xóa bộ lọc" (`Clear()`) | Tất cả tiêu chí về mặc định, khôi phục toàn bộ danh sách verified | Unit / UI | Chưa có |

### US06 — Bản đồ có ghim phòng (`T06.1`, `T06.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US06-01` | AC1 | Mở màn hình bản đồ (`room-map`) | Quan sát các ghim hiển thị | Chỉ hiển thị ghim cho các phòng đã xác minh quanh ICTU | UI | Chưa có |
| `TC-US06-02` | AC2 | Đang trên bản đồ có ghim | Chạm vào 1 ghim (kích hoạt `rtr://pin?roomId=X`) | Ghim được làm nổi bật và thẻ preview hiện thông tin tóm tắt phòng | UI | Chưa có |
| `TC-US06-03` | AC3 | Thẻ preview đang mở | Chạm vào thẻ preview | Điều hướng đúng tới `room-detail?roomId=X` | UI | Chưa có |
| `TC-US06-04` | AC4 | Kéo bản đồ ra xa khu vực ICTU | Nhấn nút "Về tâm ICTU" | Camera bản đồ quay về tọa độ `(21.5850, 105.8064)` | UI | Chưa có |

### US07 — Lưu phòng yêu thích (`T07.1`, `T07.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US07-01` | AC1 | Đang đăng nhập User 1 | Nhấn biểu tượng tim trên phòng #3 (`ToggleFavoriteAsync`) | Phòng #3 được thêm/xóa tức thì khỏi danh sách yêu thích | Contract / UI | Đã có (Contract) |
| `TC-US07-02` | AC2 | User 1 lưu phòng #3 | Đăng nhập cùng tài khoản trên thiết bị/phiên khác | Danh sách yêu thích đồng bộ qua API tài khoản | API / Sync | Chưa có |
| `TC-US07-03` | AC3 | Mở màn hình `favorites` | Quan sát danh sách | Hiển thị đúng giá thuê hiện tại và trạng thái còn trống/hết phòng (vd phòng #6) | UI | Chưa có |
| `TC-US07-04` | AC4 | Đang ở màn hình yêu thích hoặc chi tiết | Bỏ thích phòng, nhấn nút "Hoàn tác" trong vòng $\le 5$ giây (và test sau 5 giây) | Trong 5 giây khôi phục lại phòng đã bỏ; quá 5 giây toast đóng | UI | Chưa có |

### US08 — Cảnh báo tin mới (`T08.1`, `T08.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US08-01` | AC1, AC3 | Đang đăng nhập User 1 | Tạo cảnh báo (`SaveAlertAsync`), tạm dừng (`ToggleAlertAsync(false)`), xóa (`DeleteAlertAsync`) | Thao tác CRUD và bật/tắt thành công | Contract / API / UI | Đã có (Contract) |
| `TC-US08-02` | AC2 | Có cảnh báo đang bật khớp tiêu chí | Một tin mới khớp tiêu chí được duyệt thành `Available + IsVerified` | Hiển thị badge cảnh báo trong ứng dụng | API / UI | Chưa có |
| `TC-US08-03` | AC4 | Cảnh báo có `MaxDailyAlerts = 3` | Có 4 tin mới khớp tiêu chí phát hành trong cùng 1 ngày | Chỉ gửi tối đa 3 cảnh báo trong ngày cho saved search đó | Unit / API | Chưa có |

### US09 — Chủ trọ đăng tin (`T09.1`, `T09.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US09-01` | AC1 | Mở form `publish-listing` | Bỏ trống 1 trường bắt buộc hoặc chọn $< 3$ ảnh rồi nhấn Đăng tin | Chặn submit, báo lỗi rõ ràng ở các trường thiếu | UI / API | Chưa có |
| `TC-US09-02` | AC2 | Điền đủ thông tin hợp lệ + $\ge 3$ ảnh | Gửi `SaveListingAsync` / `POST /api/rooms` | Tin lưu với `Status = PendingReview` và `IsVerified = false`, chưa hiện ở list công khai | Contract / API | Đã có (Contract) |
| `TC-US09-03` | AC3 | Chủ trọ sở hữu tin đã đăng | Chỉnh sửa giá/mô tả hoặc đổi trạng thái ẩn tin (`Unavailable`) | Dữ liệu cập nhật chính xác | API / UI | Chưa có |
| `TC-US09-04` | AC4 | Upload tệp `.gif` / `.pdf` hoặc ảnh JPG $> 10$ MB | Đính kèm tệp lên form/API | Từ chối tệp không hợp lệ với thông báo định dạng (JPG/PNG) & dung lượng ($\le 10$ MB) | UI / API | Chưa có |

### US10 — Thời gian di chuyển tới trường (`T10.1`, `T10.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US10-01` | AC1, AC2 | Phòng có tọa độ hợp lệ | Tính thời gian di chuyển tới tọa độ ICTU `(21.5850, 105.8064)` và mở màn hình chi tiết | Hiển thị khoảng cách + thời gian ước tính theo xe máy, xe buýt, đi bộ | Unit / UI | Chưa có |
| `TC-US10-02` | AC3 | Giả lập dịch vụ routing không khả dụng / timeout | Gọi `TravelTimeService` | Tự động fallback sang khoảng cách đường chim bay (Haversine) mà không lỗi | Unit | Chưa có |

### US11 — So sánh phòng (`T11.1`, `T11.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US11-01` | AC1 | Giỏ so sánh trống | Thêm phòng 1, thêm trùng phòng 1, thêm phòng 2, 3, thử thêm phòng 4 | Chặn trùng phòng 1; cho phép tối đa 3 phòng; từ chối phòng thứ 4 | Unit | Đã có (Unit/Contract) |
| `TC-US11-02` | AC2 | Có 2–3 phòng trong giỏ | Mở `room-compare` | Bảng hiển thị song song giá thuê, tiền cọc, diện tích, khoảng cách ICTU, tiện ích, `SecurityScore` | UI | Chưa có |
| `TC-US11-03` | AC3 | Đang mở bảng so sánh | Nhấn "Chia sẻ dạng ảnh" | Xuất ảnh bảng so sánh và mở share sheet thành công | UI | Chưa có |

### US12 — Nội quy nhà trọ (`T12.1`, `T12.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US12-01` | AC1, AC2 | Mở chi tiết phòng #1 | Quan sát thứ tự các card trên `RoomDetailPage` | Card Nội quy liệt kê đủ 4 mục (`QuietHours`, `GuestPolicy`, `CookingRules`, `ParkingRules`) và nằm **trước** card Thông tin chủ phòng | UI | Chưa có (UI đã bố trí đúng thứ tự) |
| `TC-US12-02` | AC3 | Chủ trọ cập nhật nội quy phòng #1 | Gọi `SaveNewVersionAsync` / `POST /api/house-rules/` với dữ liệu mới | Tạo bản ghi mới có `VersionNumber` tăng lên (`v3`), `GET /api/house-rules/1` và UI phản ánh ngay | Contract / API | Đã có (Contract) / Cần test API |

### US13 — Báo cáo tin đăng (`T13.1`, `T13.2`)

| Mã TC | AC | Điều kiện đầu | Các bước thực hiện | Kết quả mong đợi | Tầng | Tình trạng Auto |
|---|---|---|---|---|---|---|
| `TC-US13-01` | AC1 | Mở bất kỳ màn hình chi tiết phòng nào | Kiểm tra các nút hành động | Nút "Báo cáo tin" luôn khả dụng trên màn hình chi tiết | UI | Chưa có |
| `TC-US13-02` | AC2, AC3 | Nhấn Báo cáo trên phòng #2 | Chọn lý do (lừa đảo / sai giá / đã cho thuê), nhập ghi chú và gửi | Bản ghi `ListingReport` lưu với `Status = Pending`, xuất hiện trong `ListPendingReportsAsync()`, UI hiện toast xác nhận | Contract / API / UI | Đã có (Contract) / Chưa có (API, UI) |
