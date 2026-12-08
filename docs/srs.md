# Đặc Tả Yêu Cầu Phần Mềm (SRS) & Use Cases — RoomToRentRadar (Group 5)

> **Phiên bản:** Sprint 1 (23/11/2026 – 04/12/2026)  
> **Nguồn yêu cầu:** [`docs/sprint-1-backlog.md`](sprint-1-backlog.md) (*06. Project Plan - Group 5 (Updated).xlsx*)  
> **Đối chiếu mã nguồn:** `RoomToRentRadar-group-5` (nhánh cục bộ `feature/group-5/T02.2-LoginUI`, commit `0d734ab`)

---

## 1. Giới Thiệu & Phạm Vi Sản Phẩm

### 1.1 Mục tiêu hệ thống
**RoomToRentRadar** là nền tảng tìm kiếm và quản lý phòng trọ dành cho sinh viên xung quanh khuôn viên **Trường Đại học Công nghệ Thông tin và Truyền thông Thái Nguyên (ICTU)** (`21.5850, 105.8064`, Quyết Thắng, TP. Thái Nguyên).

Mục tiêu Sprint 1 (**50 Story Points, 13 User Stories**) là cung cấp trải nghiệm cốt lõi cho việc tìm phòng trọ minh bạch, an toàn và thuận tiện:
- Xác thực tài khoản với JWT (`Student`, `Landlord`, `Admin`) và lưu phiên an toàn trên thiết bị.
- Duyệt danh sách phòng đã xác minh, xem chi tiết, thư viện ảnh và ảnh 360°.
- Tìm kiếm theo bộ lọc kết hợp và xem vị trí trực quan trên bản đồ quanh ICTU.
- Lưu phòng yêu thích, bật cảnh báo tin mới, so sánh tối đa 3 phòng, xem thời gian di chuyển tới ICTU.
- Chủ trọ đăng/sửa tin (qua hàng đợi duyệt của Admin ICTU), cập nhật nội quy nhà trọ, và sinh viên báo cáo tin sai phạm.

### 1.2 Thành phần kỹ thuật
- **Client đa nền tảng:** `.NET MAUI` (`.NET 10`, hỗ trợ Android & Windows).
- **Backend API:** `ASP.NET Core Web API` (`Minimal API`, cổng dev `https://localhost:63341` / `http://localhost:63343`).
- **Cơ sở dữ liệu:** `SQLite` (`AppSQLite.db3`, 6 bảng định nghĩa trong `DatabaseSchema.cs`) cùng tầng dữ liệu mẫu `IctuSeedData` và `InMemory*` fallback.

---

## 2. Tác Nhân Hệ Thống (Actors) & Phân Quyền

| Actor | Mã Role (`Constants.UserRoles`) | Mô tả & Quyền hạn chính |
|---|---|---|
| **Guest** (Khách vãng lai) | Chưa đăng nhập | Xem danh sách phòng công khai (`Available` + `IsVerified`), xem chi tiết phòng, tìm kiếm/lọc, xem bản đồ, so sánh phòng, xem nội quy. **Số điện thoại chủ trọ bị che (`MaskedLandlordPhone`)**. |
| **Student** (Sinh viên ICTU) | `Student` | Toàn bộ quyền của Guest + **xem SĐT đầy đủ của chủ trọ**, lưu & đồng bộ phòng yêu thích, tạo/tạm dừng/xóa cảnh báo tìm kiếm, gửi báo cáo tin đăng vi phạm. |
| **Landlord** (Chủ trọ) | `Landlord` | Đăng tin phòng mới (vào trạng thái `PendingReview`), chỉnh sửa/ẩn tin của mình, cập nhật nội quy nhà trọ (`HouseRuleVersion`). |
| **ICTU Admin** (Quản trị viên) | `Admin` | Xác thực tin đăng mới (`PendingReview` → `Available` + `IsVerified = true`) và xử lý hàng đợi báo cáo (`ListingReport`). |

---

## 3. Đặc Tả Chi Tiết Yêu Cầu Chức Năng & Use Cases (US01 – US13)

### UC-01: Đăng ký & Đăng nhập (US01 — 5 SP)
- **Actor:** Guest, Student, Landlord
- **Tasks:** `T01.1` (Quang — API/JWT), `T01.2` (Nam — MAUI UI/SecureStorage)
- **Contract & Model:** `IAuthService` (`CurrentUser`, `IsSignedIn`, `LoginAsync`, `RegisterAsync`, `Logout`), `UserAccount`
- **Luồng chính:**
  1. Người dùng mở màn hình Đăng ký (`Constants.Routes.Register`) hoặc Đăng nhập (`Constants.Routes.Login`).
  2. Hệ thống kiểm tra định dạng email và độ dài mật khẩu ($\ge 6$ ký tự) **(AC1)**.
  3. API xác thực thông tin, sinh JWT Token chứa `UserId` và `Role` (`Student`, `Landlord`, `Admin`) **(AC2)**.
  4. Ứng dụng MAUI lưu token vào `SecureStorage` và tự động đính kèm vào các HTTP request tiếp theo **(AC3)**.
- **Luồng ngoại lệ:** Email trùng khi đăng ký hoặc sai email/mật khẩu khi đăng nhập → trả thông báo lỗi rõ ràng, thân thiện **(AC4)**.
- **Đối chiếu mã nguồn:** `InMemoryAuthService` và `ArchitectureAndContractsTests` đã kiểm thử đủ login/register/duplicate/logout với seed user (`student@ictu.edu.vn`, `landlord@ictu.edu.vn`, `admin@ictu.edu.vn`). `AuthEndpoints.cs` và `AuthFeatureModule.cs` chưa hợp nhất code JWT/UI từ nhánh tính năng.

### UC-02: Duyệt danh sách phòng trọ đã xác minh (US02 — 4 SP)
- **Actor:** Guest, Student
- **Tasks:** `T02.1` (Thùy — Listing API), `T02.2` (Hiếu — Listing UI)
- **Contract & Model:** `IRoomListingRepository.ListVerifiedRoomsAsync(pageIndex, pageSize, sortBy)`, `RoomListing`
- **Luồng chính:**
  1. Hệ thống truy vấn danh sách phòng chỉ lấy các bản ghi có `Status == "Available"` và `IsVerified == true` **(AC4)**.
  2. Mặc định sắp xếp tăng dần theo khoảng cách tới ICTU (`sortBy = "DistanceAsc"`) **(AC1)**; hỗ trợ thêm `PriceAsc`, `PriceDesc`.
  3. Mỗi thẻ phòng hiển thị: tiêu đề (`Title`), giá thuê/tháng (`MonthlyRent`), diện tích (`Area`), khoảng cách tới ICTU (`DistanceToCampusKm`), và huy hiệu xác minh (`IsVerified`) **(AC2)**.
  4. Hỗ trợ phân trang (`pageIndex`, `pageSize`) và cuộn vô hạn; thời gian tải $\le 2$ giây cho tối đa 500 tin **(AC3)**.
- **Đối chiếu mã nguồn:** `InMemoryRoomListingRepository.ListVerifiedRoomsAsync` đã lọc và sắp xếp đúng AC1 & AC4; `HomePage.xaml` đã hiển thị danh sách phòng cơ bản. `RoomListingRepository.Listing.cs`, `RoomListingEndpoints.cs` và màn hình `RoomListPage` chuyên biệt chưa có trên nhánh cục bộ.

### UC-03: Xem chi tiết phòng & Che số điện thoại khách (US03 — 4 SP)
- **Actor:** Guest, Student
- **Tasks:** `T03.1` (Thùy — Detail API), `T03.2` (Nam — Detail UI)
- **Contract & Model:** `IRoomListingRepository.GetByIdAsync`, `GetSimilarRoomsAsync`, `RoomListing.MaskedLandlordPhone`
- **Luồng chính:**
  1. Từ danh sách hoặc bản đồ, người dùng chọn một phòng (`?roomId={id}`).
  2. Màn hình `RoomDetailPage` hiển thị đầy đủ: mô tả, giá thuê, tiền cọc, diện tích, loại phòng, tiện ích, địa chỉ, thông tin chủ trọ và nội quy **(AC1)**; kèm trạng thái (`Status`) và ngày cập nhật (`UpdatedAt`) **(AC2)**.
  3. Nếu người dùng chưa đăng nhập (Guest), SĐT chủ trọ bị che dạng `0912 *** 444` (`MaskedLandlordPhone`); chỉ mở khóa đầy đủ khi đã đăng nhập (`IAuthService.IsSignedIn == true`) **(AC4)**.
- **Luồng thay thế (Unavailable):**
  - Nếu `Status == "Unavailable"` (ví dụ Phòng #6 trong seed), màn hình hiển thị thông báo phòng đã cho thuê/không còn trống và gọi `GetSimilarRoomsAsync` (tối đa 3 phòng cùng `Ward`, gần mức `MonthlyRent`, trạng thái `Available` & `IsVerified`) để gợi ý **(AC3)**.
- **Đối chiếu mã nguồn:** `RoomDetailPage.xaml` và `RoomDetailPageModel.cs` đã cài đặt AC1, AC2 và luôn hiển thị `MaskedLandlordPhone`. Còn thiếu: kiểm tra `IAuthService.IsSignedIn` để hiện SĐT thật (AC4), phần UI gợi ý phòng tương tự khi `Unavailable` (AC3), và cần làm sạch lỗi hiển thị encoding UTF-8 trên một số chuỗi tiếng Việt trong `RoomDetailPageModel.cs`.

### UC-04: Xem thư viện ảnh & Ảnh 360° (US04 — 3 SP)
- **Actor:** Guest, Student
- **Tasks:** `T04.1` (Quang — Upload & Gallery API), `T04.2` (Hiếu — Gallery UI & 360° Viewer)
- **Contract & Model:** `RoomListing.ThumbnailUrl`, `RoomListing.PhotosJson`, `RoomListing.Panorama360Url`, Route `Constants.Routes.RoomGallery360`
- **Luồng chính:**
  1. Tại màn hình chi tiết, người dùng xem bộ sưu tập ảnh 2D (hỗ trợ tối thiểu 8 ảnh/tin) **(AC1)**.
  2. Ảnh được cache và tải lũy tiến (progressive loading) **(AC3)**; nếu danh sách ảnh rỗng thì hiển thị ảnh giữ chỗ (placeholder) **(AC4)**.
  3. Khi chọn xem ảnh 360°, ứng dụng mở trình xem tương tác HTML5 Pannellum trong `WebView` nạp `Panorama360Url` **(AC2)**.
- **Đối chiếu mã nguồn:** `IctuSeedData` đã cấp sẵn 8 ảnh cho phòng 1–5 và URL Pannellum mẫu; `PhotoGallery360Page` và `PhotoGalleryService` chưa có trên nhánh cục bộ.

### UC-05: Tìm kiếm & Lọc phòng đa tiêu chí (US05 — 5 SP)
- **Actor:** Guest, Student
- **Tasks:** `T05.1` (Thùy — Search API), `T05.2` (Nam — Filter UI)
- **Contract & Model:** `IRoomListingRepository.SearchAsync(RoomFilterCriteria)`, `RoomFilterCriteria` (`Keyword`, `MinPrice`, `MaxPrice`, `MinArea`, `MaxArea`, `RoomType`, `MaxDistanceKm`, `SortBy`, `ActiveFilterCount`, `Clear()`), Route `Constants.Routes.RoomFilter`
- **Luồng chính:**
  1. Người dùng mở bảng lọc (bottom sheet / modal), chọn kết hợp khoảng giá, khoảng diện tích, loại phòng và bán kính tối đa tới ICTU **(AC1)**.
  2. Kết quả trả về $\le 1.5$ giây **(AC2)**, luôn hiển thị tổng số kết quả và các bộ lọc đang kích hoạt (`ActiveFilterCount`) **(AC3)**.
  3. Nhấn "Xóa bộ lọc" gọi `Clear()` và khôi phục danh sách đầy đủ **(AC4)**.
- **Đối chiếu mã nguồn:** `RoomFilterCriteria` và `InMemoryRoomListingRepository.SearchAsync` đã hoàn thiện logic lọc kết hợp và được unit test xác nhận; API `RoomSearchEndpoints` và UI bộ lọc chưa có trên nhánh cục bộ.

### UC-06: Bản đồ tương tác với ghim phòng (US06 — 5 SP)
- **Actor:** Guest, Student
- **Tasks:** `T06.1` (Hiếu — Map SDK & ICTU Center), `T06.2` (Nam — Map Pins & Preview Card)
- **Constants & Route:** `Constants.IctuLatitude` (`21.5850`), `Constants.IctuLongitude` (`105.8064`), `Constants.Routes.RoomMap`
- **Luồng chính:**
  1. Bản đồ Leaflet.js + OpenStreetMap (trong MAUI `WebView`) khởi tạo tại tọa độ trung tâm ICTU và hiển thị ghim (pin) cho tất cả phòng đã xác minh **(AC1)**.
  2. Chạm vào ghim (gửi scheme `rtr://pin?roomId=X`) → làm nổi bật ghim và hiện thẻ xem trước (preview card) ở cạnh dưới **(AC2)**.
  3. Chạm vào thẻ xem trước → điều hướng sang `RoomDetailPage` **(AC3)**.
  4. Nhấn nút "Về tâm ICTU" → đưa camera bản đồ về `(21.5850, 105.8064)` **(AC4)**.
- **Đối chiếu mã nguồn:** `MapFeatureModule.cs` vẫn ở trạng thái khung chờ trên nhánh cục bộ.

### UC-07: Lưu phòng yêu thích & Hoàn tác (US07 — 3 SP)
- **Actor:** Student
- **Tasks:** `T07.1` (Quang — SQLite & Sync API), `T07.2` (Hiếu — Favorites UI & Undo)
- **Contract & Model:** `IFavoriteRepository` (`GetFavoriteRoomsAsync`, `ToggleFavoriteAsync`, `AddFavoriteAsync`, `RemoveFavoriteAsync`), `FavoriteRoom`, Route `Constants.Routes.Favorites`
- **Luồng chính:**
  1. Nhấn biểu tượng trái tim trên thẻ hoặc màn hình chi tiết → thêm/bỏ yêu thích ngay lập tức **(AC1)** và đồng bộ qua tài khoản người dùng **(AC2)**.
  2. Màn hình Yêu thích hiển thị giá thuê và trạng thái hiện tại của từng phòng **(AC3)**.
  3. Khi bỏ thích một phòng, hiển thị thông báo kèm nút Hoàn tác (Undo) có hiệu lực trong **5 giây** **(AC4)**.
- **Đối chiếu mã nguồn:** Bảng `FavoriteRoom`, `InMemoryFavoriteRepository` và contract test đã có; `FavoriteEndpoints.cs` và `FavoritesFeatureModule.cs` chưa triển khai trên nhánh cục bộ.

### UC-08: Cảnh báo tin phòng mới theo tìm kiếm đã lưu (US08 — 4 SP)
- **Actor:** Student
- **Tasks:** `T08.1` (Thùy — Alert Model & API), `T08.2` (Nam — Alert Settings UI)
- **Contract & Model:** `ISavedSearchAlertRepository` (`ListByUserAsync`, `SaveAlertAsync`, `ToggleAlertAsync`, `DeleteAlertAsync`), `SavedSearchAlert` (`MaxDailyAlerts = 3`, `AlertsSentToday`, `IsEnabled`), Route `Constants.Routes.SearchAlerts`
- **Luồng chính:**
  1. Sinh viên lưu bộ tiêu chí tìm kiếm và bật cảnh báo trong ứng dụng **(AC1)**.
  2. Khi có tin mới được duyệt khớp tiêu chí, hệ thống hiển thị huy hiệu thông báo (alert badge) **(AC2)**.
  3. Người dùng có thể tạm dừng (`ToggleAlertAsync`) hoặc xóa (`DeleteAlertAsync`) cảnh báo bất kỳ lúc nào **(AC3)**.
  4. Giới hạn gửi tối đa **3 cảnh báo/ngày** cho mỗi bộ tìm kiếm đã lưu (`AlertsSentToday < MaxDailyAlerts`) **(AC4)**.
- **Đối chiếu mã nguồn:** Schema, Model và `InMemorySavedSearchAlertRepository` đã có sẵn cột `MaxDailyAlerts = 3` và `AlertsSentToday`; chưa có API endpoint và UI cài đặt thông báo.

### UC-09: Chủ trọ đăng & quản lý tin phòng (US09 — 5 SP)
- **Actor:** Landlord (và Admin duyệt tin)
- **Tasks:** `T09.1` (Quang — Publish Form & Validation), `T09.2` (Hiếu — Create/Edit API)
- **Contract & Model:** `IRoomListingRepository.SaveListingAsync`, `UpdateStatusAsync`, `Constants.ListingStatuses.PendingReview`, Route `Constants.Routes.PublishListing`
- **Luồng chính:**
  1. Chủ trọ điền biểu mẫu bắt buộc: tiêu đề, địa chỉ, giá thuê, tiền cọc, diện tích, loại phòng và tối thiểu **3 ảnh** **(AC1)**.
  2. Hệ thống kiểm tra ảnh phải là định dạng **JPG hoặc PNG** và dung lượng tối đa **10 MB/ảnh** **(AC4)**.
  3. Tin mới lưu mặc định ở trạng thái `PendingReview` (`IsVerified = false`) chờ Admin ICTU duyệt **(AC2)**.
  4. Chủ trọ có thể sửa thông tin hoặc gỡ/tạm ẩn tin (`Unavailable`) bất kỳ lúc nào **(AC3)**.
- **Đối chiếu mã nguồn:** `InMemoryRoomListingRepository.SaveListingAsync` đã áp đúng quy tắc AC2 cho tin tạo mới; form UI và API `RoomPublishEndpoints.cs` chưa triển khai.

### UC-10: Xem thời gian di chuyển ước tính tới ICTU (US10 — 3 SP)
- **Actor:** Guest, Student
- **Tasks:** `T10.1` (Thùy — TravelTimeService), `T10.2` (Quang — TravelTimeCardView)
- **Model & Constants:** `RoomListing` (`DistanceToCampusKm`, `MotorbikeMinutes`, `BusMinutes`, `WalkMinutes`), `Constants.IctuLatitude/IctuLongitude`
- **Luồng chính:**
  1. Trên màn hình chi tiết phòng, hệ thống hiển thị khoảng cách và thời gian di chuyển ước tính bằng **xe máy, xe buýt và đi bộ** **(AC1)** với điểm đến mặc định là khuôn viên **ICTU** **(AC2)**.
  2. Nếu dịch vụ định tuyến không khả dụng, hệ thống dùng khoảng cách đường chim bay (Haversine) làm phương án dự phòng **(AC3)**.
- **Đối chiếu mã nguồn:** Dữ liệu mẫu và thuộc tính trên `RoomListing` đã có đủ 3 thời gian di chuyển; `TravelTimeService` và `TravelTimeCardView` chưa được tạo.

### UC-11: So sánh tối đa 3 phòng song song (US11 — 3 SP)
- **Actor:** Guest, Student
- **Tasks:** `T11.1` (Hiếu — Comparison Model & Screen), `T11.2` (Thùy — Test & Share as Image)
- **Service & Model:** `ComparisonBasketService` (`MaxComparisonRooms = 3`, `TryAddRoom`, `RemoveRoom`, `Clear`), `RoomListing.SecurityScore`, Route `Constants.Routes.RoomCompare`
- **Luồng chính:**
  1. Người dùng thêm tối đa **3 phòng** khác nhau vào giỏ so sánh **(AC1)**.
  2. Bảng so sánh đối chiếu song song: giá thuê, tiền cọc, diện tích, khoảng cách tới ICTU, tiện ích và điểm an ninh (`SecurityScore`) **(AC2)**.
  3. Người dùng có thể chia sẻ bảng so sánh dưới dạng hình ảnh **(AC3)**.
- **Đối chiếu mã nguồn:** `ComparisonBasketService` đã hoàn thiện và có unit test kiểm tra giới hạn 3 phòng duy nhất; `RoomComparePage` và chức năng xuất/chia sẻ ảnh chưa triển khai.

### UC-12: Xem & cập nhật nội quy nhà trọ theo phiên bản (US12 — 3 SP)
- **Actor:** Guest, Student, Landlord
- **Tasks:** `T12.1` (Nam — House Rules Model & API), `T12.2` (Quang — Expandable UI)
- **Contract & Model:** `IHouseRuleRepository` (`GetHistoryByRoomAsync`, `SaveNewVersionAsync`), `HouseRuleVersion`, Route `Constants.Routes.HouseRules`
- **Luồng chính:**
  1. Màn hình chi tiết phòng hiển thị 4 nhóm nội quy: giờ yên tĩnh (`QuietHours`), quy định khách (`GuestPolicy`), nấu ăn (`CookingRules`) và gửi xe (`ParkingRules`) **(AC1)**.
  2. Phần nội quy được đặt trước khu vực thông tin liên hệ chủ trọ để sinh viên đọc trước khi gọi **(AC2)**.
  3. Chủ trọ cập nhật nội quy qua `POST /api/house-rules/` tạo phiên bản mới (`VersionNumber` tự tăng) và thay đổi phản ánh ngay lập tức **(AC3)**.
- **Đối chiếu mã nguồn:** `HouseRuleEndpoints.cs` (`GET /api/house-rules/{roomId}`, `POST /api/house-rules/`) đã được cài đặt; `RoomDetailPage.xaml` đã đặt card Nội quy ngay phía trên card Thông tin chủ phòng (đạt AC1, AC2). Còn thiếu UI mở rộng/lịch sử phiên bản (`HouseRulesView`) và luồng chủ trọ chỉnh sửa trực tiếp trên app.

### UC-13: Báo cáo tin đăng vi phạm (US13 — 3 SP)
- **Actor:** Student
- **Tasks:** `T13.1` (Hiếu — Report API & Queue), `T13.2` (Thùy — Report Dialog & Toast)
- **Contract & Model:** `IListingReportRepository` (`SubmitReportAsync`, `ListPendingReportsAsync`), `ListingReport`, Route `Constants.Routes.ReportListing`
- **Luồng chính:**
  1. Mọi màn hình chi tiết phòng đều có nút/hành động **Báo cáo tin** **(AC1)**.
  2. Người dùng chọn lý do (lừa đảo / sai giá / đã cho thuê) và nhập ghi chú bổ sung **(AC2)**.
  3. Báo cáo được đưa vào hàng đợi kiểm duyệt của ICTU Admin (`Status = "Pending"`) và hiển thị thông báo xác nhận (toast) **(AC3)**.
- **Đối chiếu mã nguồn:** Bảng `ListingReport`, `InMemoryListingReportRepository` và unit test đã có; `ReportEndpoints.cs` và giao diện hộp thoại báo cáo chưa triển khai.

---

## 4. Kiến Trúc Dữ Liệu & API

### 4.1 Lược đồ cơ sở dữ liệu SQLite (`DatabaseSchema.cs`)
1. **`UserAccount`**: `Id`, `FullName`, `Email` (`UNIQUE`), `PasswordHash`, `Phone`, `Role`, `SelectedCampus` (default `'ICTU'`), `CreatedAt`.
2. **`RoomListing`**: `Id`, `Title`, `Description`, `MonthlyRent`, `Deposit`, `Area`, `RoomType`, `Address`, `Ward`, `Latitude`, `Longitude`, `DistanceToCampusKm`, `MotorbikeMinutes`, `BusMinutes`, `WalkMinutes`, `AmenitiesCsv`, `ThumbnailUrl`, `PhotosJson`, `Panorama360Url`, `LandlordId`, `LandlordName`, `LandlordPhone`, `Status`, `IsVerified`, `SecurityScore`, `QuietHours`, `GuestPolicy`, `CookingRules`, `ParkingRules`, `RulesVersion`, `UpdatedAt`.
3. **`FavoriteRoom`**: `Id`, `UserId`, `RoomId`, `CreatedAt`.
4. **`SavedSearchAlert`**: `Id`, `UserId`, `Name`, `MinPrice`, `MaxPrice`, `MinArea`, `MaxDistanceKm`, `RoomType`, `CenterLatitude`, `CenterLongitude`, `RadiusKm`, `PolygonJson`, `IsEnabled`, `AlertsSentToday`, `MaxDailyAlerts` (default `3`), `CreatedAt`.
5. **`HouseRuleVersion`**: `Id`, `RoomId`, `VersionNumber`, `QuietHours`, `GuestPolicy`, `CookingRules`, `ParkingRules`, `UpdatedAt`.
6. **`ListingReport`**: `Id`, `RoomId`, `ReporterUserId`, `Reason`, `Note`, `Status` (default `'Pending'`), `CreatedAt`.

### 4.2 Danh mục API Endpoints (`RoomToRentRadar.Api`)

| Module | Nhóm Route | Endpoint theo thiết kế | Trạng thái trên nhánh cục bộ |
|---|---|---|---|
| Health | `/api/health` | `GET /api/health` | Đã cài đặt |
| `HouseRuleEndpoints` | `/api/house-rules` | `GET /{roomId:int}`, `POST /` | **Đã cài đặt** |
| `AuthEndpoints` | `/api/auth` | `POST /login`, `POST /register` | Khung `TODO` (T01.1) |
| `RoomListingEndpoints` | `/api/rooms` | `GET /` (`pageIndex`, `pageSize`, `sortBy`) | Khung `TODO` (T02.1) |
| `RoomDetailEndpoints` | `/api/rooms` | `GET /{id:int}`, `GET /{id:int}/similar` | Khung `TODO` (T03.1) |
| `RoomSearchEndpoints` | `/api/rooms` | `POST /search` (`RoomFilterCriteria`) | Khung `TODO` (T05.1) |
| `RoomPublishEndpoints` | `/api/rooms` | `POST /`, `PATCH /{id:int}/status` | Khung `TODO` (T09.2) |
| `FavoriteEndpoints` | `/api/favorites` | `GET /{userId:int}`, `POST /toggle` | Khung `TODO` (T07.1) |
| `AlertEndpoints` | `/api/alerts` | `GET`, `POST`, `DELETE` | Khung `TODO` (T08.1) |
| `ReportEndpoints` | `/api/reports` | `POST /`, `GET /pending` | Khung `TODO` (T13.1) |

---

## 5. Yêu Cầu Phi Chức Năng (NFRs)

| Nhóm | Yêu cầu cụ thể | Nguồn |
|---|---|---|
| **Hiệu năng (Performance)** | Danh sách phòng tải $\le 2$ giây cho tối đa 500 tin; tìm kiếm kết hợp bộ lọc phản hồi $\le 1.5$ giây. | US02 AC3, US05 AC2 |
| **An toàn luồng (Concurrency & UI)** | Không chặn UI thread trên MAUI bằng `.Result` / `.Wait()`; khởi tạo SQLite an toàn đa luồng với `SemaphoreSlim`. | `preflight.ps1`, `RentalDatabaseService` |
| **Bảo mật & Quyền riêng tư** | JWT chứa `UserId` và `Role`; lưu token trong `SecureStorage`; che SĐT chủ trọ đối với Guest (`MaskedLandlordPhone`); mật khẩu $\ge 6$ ký tự. | US01 AC1–AC3, US03 AC4 |
| **Giới hạn dữ liệu & Media** | Đăng tin tối thiểu 3 ảnh, gallery hỗ trợ $\ge 8$ ảnh; ảnh định dạng JPG/PNG $\le 10$ MB; tối đa 3 cảnh báo/ngày/saved search; tối đa 3 phòng so sánh. | US04 AC1, US08 AC4, US09 AC1/AC4, US11 AC1 |
| **Độ tin cậy & Kiến trúc** | Mọi `PageModel` dùng Constructor Injection; fallback qua `InMemory*` khi repository SQLite chưa gắn vào DI. | `AGENTS.md`, `InfrastructureModule` |

---

## 6. Tổng Hợp Khoảng Trống Giữa Đặc Tả & Mã Nguồn Hiện Tại

1. **Hợp nhất nhánh tính năng:** Các nhánh `origin/feature/group-5/*` (như `T01.1`, `T02.2-listing-screen`, `T04.1`, `T04.2`, `T06.1`, `T07.1`, `T07.2`) chưa được merge vào `group-5` và nhánh cục bộ hiện tại.
2. **Hoàn thiện US03 trên `RoomDetailPage`:** Cần inject `IAuthService` vào `RoomDetailPageModel` để hiển thị SĐT đầy đủ khi `IsSignedIn == true` (AC4), bổ sung khối gợi ý phòng tương tự khi `Status == "Unavailable"` (AC3), và chuẩn hóa lại các chuỗi tiếng Việt bị lỗi encoding trong `RoomDetailPageModel.cs` và `HomePage.xaml`.
3. **Các phần chưa có mã nguồn triển khai trên nhánh cục bộ:** 8 module API còn `TODO`, các partial overrides của `RoomListingRepository` (`Listing`, `Detail`, `Search`, `Publish`), `TravelTimeService`, và UI các màn hình `Login/Register`, `RoomList`, `PhotoGallery360`, `RoomFilter`, `RoomMap`, `Favorites`, `SearchAlerts`, `PublishListing`, `RoomCompare`, `ReportListing`.
4. **Đồng bộ số liệu kế hoạch:** Xác nhận lại với PO/Scrum Master về chênh lệch tổng giờ giữa bảng tổng hợp (`122 giờ`) và tổng cộng 26 task (`132 giờ`) so với NET capacity `120 giờ`.
