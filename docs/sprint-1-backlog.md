# Sprint 1 Backlog — RoomToRentRadar (Group 5)

> **Nguồn:** *06. Project Plan - Group 5 (Updated).xlsx* (sheet **Sprint 1**, **Tasks**, **Sprint 1 Tracking**).  
> Đây là nguồn chính về **User Story và Acceptance Criteria (AC)** cho người và AI Agent (xem [`CLAUDE.md`](../CLAUDE.md)).  
> AC giữ nguyên văn tiếng Anh như bản kế hoạch để tránh sai nghĩa khi dịch.  
> Khi bảng kế hoạch thay đổi, cập nhật file này trong cùng Pull Request.

---

## Tóm tắt Sprint 1

| Mục | Giá trị |
|---|---|
| **Sprint goal** | Deliver the core room-discovery experience: JWT authentication, verified listings, room details and photos, price/area/map pins search, favourites, alerts, landlord publishing, comparison, house rules, and listing reports. |
| **Thời gian** | 10 ngày làm việc: 23/11/2026 – 04/12/2026 |
| **Năng lực (NET capacity)** | 120 giờ, 4 developer |
| **Story points** | 50 (13 user story, 26 task, tổng ước lượng 122 giờ theo bảng tổng hợp; cộng chi tiết 26 task ra 132 giờ) |
| **Sản phẩm** | .NET MAUI app (Android & Windows) + ASP.NET Core Web API + SQLite |

### Thành viên

| Họ tên | Vai trò |
|---|---|
| Vũ Huy Lượng | Product Owner |
| Nguyễn Đăng Quang | Developer, Tech Lead; Scrum Master từ khi Nguyễn Văn Đức rời nhóm |
| Lâm Minh Hiếu | Developer |
| Phạm Thị Thùy | Developer |
| Liễu Hải Nam | Developer |

### Trạng thái task (theo Sprint 1 Tracking)

| Todo | Doing | Done |
|---|---|---|
| 13 | 11 | 2 |

---

## US01 — Đăng ký & đăng nhập (User Authentication & JWT) · 5 SP

**User story:** As a student or landlord, I want to register and sign in with email and password so that I can access personalized features.

**Giải thích:** Backend Identity, JWT Token generation, and client SecureStorage caching.

**Acceptance Criteria:**
- **AC1:** Validates student email format and password strength (≥ 6 characters).
- **AC2:** Generates JWT token containing User ID and Role (Student, Landlord, Admin).
- **AC3:** MAUI client securely stores token and automatically attaches it to API requests.
- **AC4:** Shows clear, friendly error messages on invalid credentials.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T01.1 | Build ASP.NET Core Identity & JWT Token API with Student & Landlord roles | Nguyễn Đăng Quang | 6 | High | Done | 23/11 | 24/11 |
| T01.2 | Build MAUI Login & Register screens with SecureStorage token caching | Liễu Hải Nam | 6 | High | Done | 23/11 | 24/11 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `RoomToRentRadar.Core/Abstractions/Auth/IAuthService.cs`, `RoomToRentRadar.Core/Models/UserAccount.cs`
- Routes: `Constants.Routes.Login` (`"login"`), `Constants.Routes.Register` (`"register"`)
- Target files: `RoomToRentRadar.Api/Endpoints/AuthEndpoints.cs`, `RoomToRentRadar/Features/Auth/AuthFeatureModule.cs`
- Trạng thái trên nhánh cục bộ hiện tại (`feature/group-5/T02.2-LoginUI`): Đã có `InMemoryAuthService` + `ArchitectureAndContractsTests`; `AuthEndpoints.cs` và `AuthFeatureModule.cs` vẫn ở trạng thái khung chờ merge từ nhánh tính năng (`origin/feature/group-5/T01.1-auth-api`).

---

## US02 — Xem danh sách phòng (Browse rental listings) · 4 SP

**User story:** As a student, I want to browse a list of verified rental rooms near my campus so that I can compare options quickly.

**Giải thích:** Read-heavy listing screen with pagination and caching.

**Acceptance Criteria:**
- **AC1:** The list is sorted by distance from ICTU campus by default.
- **AC2:** Each card shows title, monthly rent, area, distance to campus, and verification badge.
- **AC3:** The list loads within 2 seconds for up to 500 listings.
- **AC4:** Only listings with status Available and Verified are displayed.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T02.1 | Build listing API with pagination and sorting | Phạm Thị Thùy | 6 | High | Doing | 24/11 | 24/11 |
| T02.2 | Build listing screen, room cards, and infinite scroll | Lâm Minh Hiếu | 6 | High | Doing | 24/11 | 25/11 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IRoomListingRepository.ListVerifiedRoomsAsync`, `RoomListing`
- Route: `Constants.Routes.RoomList` (`"room-list"`), baseline tại `HomePage` (`Constants.Routes.Home`)
- Target files: `RoomListingRepository.Listing.cs`, `RoomListingEndpoints.cs`, `Features/Rooms/RoomsFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: `InMemoryRoomListingRepository` lọc đúng `IsVerified && Status == "Available"` và sắp xếp `DistanceAsc`; `HomePage.xaml` đã hiển thị danh sách phòng mẫu và điều hướng tới `RoomDetailPage`. `RoomListingEndpoints.cs` và `RoomListingRepository.Listing.cs` vẫn là khung chờ.

---

## US03 — Xem chi tiết phòng (View room details) · 4 SP

**User story:** As a student, I want to view the full details of a room so that I can decide whether it suits me.

**Giải thích:** Multiple data sections on a read-only screen.

**Acceptance Criteria:**
- **AC1:** Details include description, rent, deposit, area, room type, amenities, address, landlord contact, and house rules.
- **AC2:** The screen shows the listing status and last-updated date.
- **AC3:** If the listing is unavailable, the app shows a message and suggests similar rooms.
- **AC4:** Landlord phone number is masked for guests and unmasked only for signed-in users.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T03.1 | Build room detail API (description, amenities, rules) | Phạm Thị Thùy | 5 | High | Doing | 25/11 | 25/11 |
| T03.2 | Build room detail screen and guest contact masking | Liễu Hải Nam | 6 | High | Doing | 25/11 | 26/11 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IRoomListingRepository.GetByIdAsync`, `GetSimilarRoomsAsync`, `RoomListing.MaskedLandlordPhone`
- Route: `Constants.Routes.RoomDetail` (`"room-detail"`)
- Target files: `RoomListingRepository.Detail.cs`, `RoomDetailEndpoints.cs`, `Features/Rooms/RoomDetailPage.xaml(.cs)`, `RoomDetailPageModel.cs`, `RoomsFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: `RoomDetailPage.xaml` và `RoomDetailPageModel.cs` đã được tạo và đăng ký trong `RoomsFeatureModule.cs`, hiển thị hầu hết thông tin AC1, AC2 và `MaskedLandlordPhone`; chưa tích hợp `IAuthService` để bỏ che SĐT khi đã đăng nhập (AC4) và chưa hiển thị danh sách gợi ý phòng tương tự khi `Unavailable` (AC3). `RoomDetailEndpoints.cs` và `RoomListingRepository.Detail.cs` còn `TODO`.

---

## US04 — Thư viện ảnh & ảnh 360° (Photo gallery and 360° view) · 3 SP

**User story:** As a student, I want to view a photo gallery and 360° room views so that I can assess the room remotely.

**Giải thích:** Media handling: upload, caching, and a 360° viewer.

**Acceptance Criteria:**
- **AC1:** The gallery supports at least 8 photos per listing.
- **AC2:** 360° photos open in an interactive viewer.
- **AC3:** Images are cached and load progressively.
- **AC4:** A placeholder is shown when a listing has no photo.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T04.1 | Build photo upload pipeline and gallery API | Nguyễn Đăng Quang | 5 | Medium | Doing | 26/11 | 26/11 |
| T04.2 | Build photo gallery UI and 360° viewer | Lâm Minh Hiếu | 5 | Medium | Doing | 26/11 | 27/11 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Model: `RoomListing.ThumbnailUrl`, `RoomListing.PhotosJson` (seed có 8 ảnh cho phòng 1–5), `RoomListing.Panorama360Url` (link Pannellum mẫu)
- Route: `Constants.Routes.RoomGallery360` (`"room-gallery-360"`)
- Trạng thái trên nhánh cục bộ: Dữ liệu seed và model đã sẵn sàng; nhánh tính năng `origin/feature/group-5/T04.1-photo-api` và `T04.2-photo-gallery-360` chưa merge vào nhánh cục bộ.

---

## US05 — Tìm phòng theo bộ lọc (Search rooms by filters) · 5 SP

**User story:** As a student, I want to search rooms by price, area, and location so that I can narrow the results to my budget and needs.

**Giải thích:** Several combinable filters and a search API.

**Acceptance Criteria:**
- **AC1:** Filters include price range, area range, room type, and maximum distance to campus.
- **AC2:** Filters can be combined and results update within 1.5 seconds.
- **AC3:** The result count and active filters are always visible.
- **AC4:** The Clear filters action restores the full list.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T05.1 | Build search API with price, area, and distance filters | Phạm Thị Thùy | 6 | High | Doing | 27/11 | 27/11 |
| T05.2 | Build filter bottom sheet, active filters, and result counter | Liễu Hải Nam | 5 | High | Doing | 27/11 | 30/11 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `RoomFilterCriteria` (`Keyword`, `MinPrice`, `MaxPrice`, `MinArea`, `MaxArea`, `RoomType`, `MaxDistanceKm`, `SortBy`, `ActiveFilterCount`, `Clear()`), `IRoomListingRepository.SearchAsync`
- Route: `Constants.Routes.RoomFilter` (`"room-filter"`)
- Target files: `RoomListingRepository.Search.cs`, `RoomSearchEndpoints.cs`, `Features/Rooms/RoomFilterModalPage.xaml(.cs)`, `RoomFilterPageModel.cs`
- Trạng thái trên nhánh cục bộ: Logic lọc kết hợp đã có trong `InMemoryRoomListingRepository.SearchAsync` và được test trong `ArchitectureAndContractsTests`; phần API endpoint và màn hình bộ lọc chưa có trên nhánh cục bộ.

---

## US06 — Bản đồ có ghim phòng (Interactive Map pins) · 5 SP

**User story:** As a student, I want to view rental rooms on an interactive map with pins and preview cards so that I can see their exact location.

**Giải thích:** Native map SDK, interactive pins, and bottom preview cards.

**Acceptance Criteria:**
- **AC1:** Map displays interactive pins for all verified rooms around ICTU.
- **AC2:** Tapping a pin highlights it and reveals a room preview card.
- **AC3:** Tapping the preview card navigates to the full room detail screen.
- **AC4:** Center map button resets camera to ICTU campus.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T06.1 | Integrate Map SDK with ICTU campus center coordinates | Lâm Minh Hiếu | 6 | High | Doing | 30/11 | 30/11 |
| T06.2 | Build map pins, preview cards, and room pin navigation | Liễu Hải Nam | 6 | High | Todo | 30/11 | 01/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Constants: `Constants.IctuLatitude` (`21.5850`), `Constants.IctuLongitude` (`105.8064`), `Constants.Routes.RoomMap` (`"room-map"`)
- Giải pháp kỹ thuật theo `SKILL.md`: `WebView` nhúng Leaflet.js + OpenStreetMap, tương tác qua scheme `rtr://pin?roomId=X`
- Trạng thái trên nhánh cục bộ: `MapFeatureModule.cs` đang ở trạng thái khung chờ (`origin/feature/group-5/T06.1-room-map` chưa merge).

---

## US07 — Lưu phòng yêu thích (Save favourite rooms) · 3 SP

**User story:** As a student, I want to save favourite rooms so that I can revisit and compare them later.

**Giải thích:** Local SQLite storage, account sync, and undo toast.

**Acceptance Criteria:**
- **AC1:** A heart icon adds or removes a room from favourites instantly.
- **AC2:** Favourites sync across devices through the user account.
- **AC3:** The favourites screen shows the current price and availability of each room.
- **AC4:** Removing a favourite can be undone within 5 seconds.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T07.1 | Build local SQLite favorites table and API sync | Nguyễn Đăng Quang | 5 | Medium | Doing | 01/12 | 01/12 |
| T07.2 | Build favorite heart button, favorites screen, and undo | Lâm Minh Hiếu | 5 | Medium | Doing | 01/12 | 02/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IFavoriteRepository`, `FavoriteRoom`, bảng SQLite `FavoriteRoom`
- Route: `Constants.Routes.Favorites` (`"favorites"`)
- Target files: `FavoriteEndpoints.cs`, `FavoritesFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: Bảng SQLite và `InMemoryFavoriteRepository` đã sẵn sàng; `FavoriteEndpoints.cs` và `FavoritesFeatureModule.cs` chưa merge code triển khai thực tế từ remote.

---

## US08 — Cảnh báo tin mới (New-listing alerts) · 4 SP

**User story:** As a student, I want to receive alerts when new rooms match my saved search so that I do not miss good options.

**Giải thích:** In-app notifications, saved-search criteria, and alert settings.

**Acceptance Criteria:**
- **AC1:** In-app alerts can be enabled for any saved search criteria.
- **AC2:** An alert badge is shown when a matching listing is published.
- **AC3:** Users can pause or delete an alert at any time.
- **AC4:** No more than 3 alerts are sent per saved search per day.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T08.1 | Build saved-search model and alert criteria API | Phạm Thị Thùy | 5 | High | Todo | 02/12 | 02/12 |
| T08.2 | Build in-app alert notification settings UI | Liễu Hải Nam | 5 | High | Todo | 02/12 | 02/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `ISavedSearchAlertRepository`, `SavedSearchAlert` (`MaxDailyAlerts = 3`, `AlertsSentToday`, `IsEnabled`), bảng SQLite `SavedSearchAlert`
- Route: `Constants.Routes.SearchAlerts` (`"search-alerts"`)
- Target files: `AlertEndpoints.cs`, `AlertsFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: Schema, Model, `InMemorySavedSearchAlertRepository` và contract test đã có; API endpoints và UI cài đặt thông báo chưa triển khai.

---

## US09 — Chủ trọ đăng tin (Publish a listing) · 5 SP

**User story:** As a landlord, I want to publish a room listing with photos and details so that students can find my room.

**Giải thích:** Create/update flow with validation and image upload.

**Acceptance Criteria:**
- **AC1:** Required fields are title, address, rent, deposit, area, room type, and at least 3 photos.
- **AC2:** A new listing is saved as Pending review until verified by ICTU Admin.
- **AC3:** The landlord can edit or unpublish their listing at any time.
- **AC4:** Images must be JPG or PNG and at most 10 MB each.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T09.1 | Build listing creation form and input validation | Nguyễn Đăng Quang | 6 | High | Todo | 02/12 | 03/12 |
| T09.2 | Build listing create/edit API with pending review status | Lâm Minh Hiếu | 6 | High | Todo | 02/12 | 03/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IRoomListingRepository.SaveListingAsync`, `UpdateStatusAsync`, `Constants.ListingStatuses.PendingReview`
- Route: `Constants.Routes.PublishListing` (`"publish-listing"`)
- Target files: `RoomListingRepository.Publish.cs`, `RoomPublishEndpoints.cs`, `LandlordFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: `InMemoryRoomListingRepository.SaveListingAsync` đã tự gán `Status = PendingReview` và `IsVerified = false` cho tin mới (khớp AC2); UI form đăng tin và API endpoints đang `Todo`.

---

## US10 — Thời gian di chuyển tới trường (Travel time to campus) · 3 SP

**User story:** As a student, I want to see the estimated travel time from a room to my campus so that I can judge the commute.

**Giải thích:** Travel time calculation service and fallback distance logic.

**Acceptance Criteria:**
- **AC1:** Detail screen shows distance and estimated travel time by motorbike, bus, and walking.
- **AC2:** The estimate uses ICTU campus as destination.
- **AC3:** If routing service is unavailable, straight-line distance is shown as fallback.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T10.1 | Build distance & estimated travel time calculation service | Phạm Thị Thùy | 5 | Medium | Todo | 03/12 | 03/12 |
| T10.2 | Display travel time cards (motorbike, bus, walking) on detail screen | Nguyễn Đăng Quang | 4 | Medium | Todo | 03/12 | 03/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Model & Seed: `RoomListing` đã có sẵn các trường `DistanceToCampusKm`, `MotorbikeMinutes`, `BusMinutes`, `WalkMinutes` và `Constants.IctuLatitude/IctuLongitude`.
- Target files: `RoomToRentRadar.Core/Services/TravelTimeService.cs`, `RoomToRentRadar/Pages/Controls/TravelTimeCardView.xaml(.cs)`
- Trạng thái trên nhánh cục bộ: `RoomDetailPage.xaml` mới hiển thị `DistanceText` (`DistanceToCampusKm`); chưa có `TravelTimeService` và thẻ hiển thị thời gian đi xe máy / xe buýt / đi bộ.

---

## US11 — So sánh phòng (Compare rooms) · 3 SP

**User story:** As a student, I want to compare up to three rooms side by side so that I can choose more confidently.

**Giải thích:** Comparison matrix and share-as-image capability.

**Acceptance Criteria:**
- **AC1:** Users can add up to 3 rooms to the comparison table.
- **AC2:** The table compares rent, deposit, area, distance to ICTU, amenities, and security score.
- **AC3:** The comparison table can be shared as an image.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T11.1 | Build room comparison data model and comparison screen | Lâm Minh Hiếu | 5 | Low | Todo | 03/12 | 04/12 |
| T11.2 | Test comparison table and share comparison view | Phạm Thị Thùy | 3 | Low | Todo | 04/12 | 04/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Service & Model: `ComparisonBasketService` (`MaxComparisonRooms = 3`, `TryAddRoom`, `RemoveRoom`, `Clear`), `RoomListing.SecurityScore`
- Route: `Constants.Routes.RoomCompare` (`"room-compare"`)
- Trạng thái trên nhánh cục bộ: `ComparisonBasketService` đã có và được kiểm thử unit test; màn hình `RoomComparePage` và chức năng chia sẻ ảnh chưa triển khai.

---

## US12 — Nội quy nhà trọ (House rules) · 3 SP

**User story:** As a student, I want to view the house rules and building regulations of a room so that I know what living there is like.

**Giải thích:** Structured rules read model and expandable UI.

**Acceptance Criteria:**
- **AC1:** Detail screen lists quiet hours, guest policy, cooking rules, and parking regulations.
- **AC2:** Rules are shown before the user contacts the landlord.
- **AC3:** The landlord can update rules, and changes are reflected immediately.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T12.1 | Build house rules model and API | Liễu Hải Nam | 4 | Low | Todo | 04/12 | 04/12 |
| T12.2 | Build house rules UI section with expandable view | Nguyễn Đăng Quang | 4 | Low | Todo | 04/12 | 04/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IHouseRuleRepository`, `HouseRuleVersion`, bảng SQLite `HouseRuleVersion`, các trường nội quy trên `RoomListing`
- Route: `Constants.Routes.HouseRules` (`"house-rules"`)
- Target files: `HouseRuleEndpoints.cs`, `RoomDetailPage.xaml`
- Trạng thái trên nhánh cục bộ: `HouseRuleEndpoints.cs` đã cài đặt xong `GET /api/house-rules/{roomId}` và `POST /api/house-rules/` (dùng `IHouseRuleRepository`, đang fallback `InMemoryHouseRuleRepository`); `RoomDetailPage.xaml` đã hiển thị phần nội quy (giờ yên tĩnh, khách đến chơi, nấu ăn, gửi xe) phía trên thẻ thông tin chủ phòng (đáp ứng AC1, AC2), nhưng chưa có view mở rộng/lịch sử phiên bản (`HouseRulesView`) và cập nhật từ phía chủ trọ.

---

## US13 — Báo cáo tin đăng (Report a listing) · 3 SP

**User story:** As a student, I want to report a suspicious or inaccurate listing so that the platform stays trustworthy.

**Giải thích:** Moderation queue integration and user reporting dialog.

**Acceptance Criteria:**
- **AC1:** A Report action is available on every listing detail screen.
- **AC2:** The user chooses a reason (fraud, incorrect price, already rented) and adds a note.
- **AC3:** Report is queued for ICTU Admin review and confirmation toast is displayed.

| Task | Mô tả | Người làm | Giờ | Ưu tiên | Trạng thái | Bắt đầu | Kết thúc |
|---|---|---|---|---|---|---|---|
| T13.1 | Build listing report API and moderation queue entry | Lâm Minh Hiếu | 4 | Medium | Todo | 04/12 | 04/12 |
| T13.2 | Build report dialog UI and user confirmation toast | Phạm Thị Thùy | 3 | Medium | Todo | 04/12 | 04/12 |

**Ánh xạ mã nguồn (`RoomToRentRadar-group-5`):**
- Contract & Model: `IListingReportRepository`, `ListingReport`, bảng SQLite `ListingReport`
- Route: `Constants.Routes.ReportListing` (`"report-listing"`)
- Target files: `ReportEndpoints.cs`, `ReportsFeatureModule.cs`
- Trạng thái trên nhánh cục bộ: Schema, Model, `InMemoryListingReportRepository` và contract test đã sẵn sàng; `ReportEndpoints.cs` và dialog báo cáo trên `RoomDetailPage` chưa triển khai.

---

## Tổng hợp theo người làm

| Người làm | Task | Tổng giờ |
|---|---|---|
| Nguyễn Đăng Quang | T01.1, T04.1, T07.1, T09.1, T10.2, T12.2 | 30 |
| Lâm Minh Hiếu | T02.2, T04.2, T06.1, T07.2, T09.2, T11.1, T13.1 | 37 |
| Phạm Thị Thùy | T02.1, T03.1, T05.1, T08.1, T10.1, T11.2, T13.2 | 33 |
| Liễu Hải Nam | T01.2, T03.2, T05.2, T06.2, T08.2, T12.1 | 32 |
| **Tổng** | **26 task** | **132** |

> Bảng **Tasks** của kế hoạch ghi tổng 122 giờ, trong khi cộng ước lượng 26 task ra 132 giờ. Cần PO/Scrum Master xác nhận lại con số.
