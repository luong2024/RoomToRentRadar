# RoomToRentRadar — Architecture Guide (Group 1)

Practical architecture and structure rules for the group-1 codebase. This document describes what the
repository actually uses today. Update it when an architecture decision changes.

## 1. Architecture decisions

| Area | Decision |
| --- | --- |
| Mobile app | Layer-first folders + MVVM (CommunityToolkit.Mvvm) |
| Backend | Hexagonal architecture (Ports & Adapters); ASP.NET Core is the inbound HTTP adapter |
| Database | EF Core 10 + SQLite, hidden behind repository ports |
| Contracts | `RoomToRentRadar.Shared` — DTOs shared by API and mobile app |
| Communication | REST/JSON, cursor pagination |
| DI | Microsoft.Extensions.DependencyInjection everywhere |
| Tests | NUnit 4 for unit, integration and UI tests |

## 2. Repository layout

```text
RoomToRentRadar.slnx
RoomToRentRadar/                  .NET MAUI app (Android, iOS, Mac Catalyst, Windows)
RoomToRentRadar.Shared/           DTOs shared by API and app
backend/
├── RoomToRentRadar.Domain/            EF Core entities and domain enums
├── RoomToRentRadar.Ports/             Inbound/outbound ports and use-case models
├── RoomToRentRadar.UseCases/          Application services orchestrating the ports
├── RoomToRentRadar.SqliteDataAccess/  EF Core DbContext, migrations, repositories, seeding
├── RoomToRentRadar.Infrastructure/    External adapters (photos, tokens, routing, background jobs)
├── RoomToRentRadar.Api/               ASP.NET Core API — inbound adapter + composition root
└── RoomToRentRadar.Api.Tests/         API unit + integration tests
RoomToRentRadarUnitTests/         Mobile ViewModel unit tests
docs/                             Architecture and process documentation
```

Do not move projects into `src/` / `tests/` without updating the solution and CI.

## 3. Mobile application (`RoomToRentRadar/`)

### 3.1 Folder structure

```text
RoomToRentRadar/
├── Constants/            API endpoints and Shell routes
├── Controls/             Reusable XAML controls (state feedback, skeletons, backdrop)
├── Extensions/           IServiceCollection composition (AddMobileInfrastructure/AddMobileFeatures)
├── Helpers/              Stateless helpers (media URLs, directions URLs)
├── Models/               App-only models (not API DTOs)
├── Services/
│   ├── Api/              HTTP clients and API wrappers
│   ├── Auth/             Authentication, token store, HTTP handler
│   ├── ErrorHandling/    IErrorHandler implementations
│   ├── Interactions/     Alerts, snackbars, undo
│   ├── Media/            Device media picking (profile avatar, listing photos)
│   ├── Navigation/       Shell navigation abstraction
│   ├── Profile/          Session-scoped avatar and settings store
│   ├── Storage/          Local preference stores
│   └── ...               App services (favourites, comparison, security score)
├── Validations/          Form and photo validation
├── ViewModels/           All page view models
├── Views/                All pages
├── Platforms/            Platform-specific code
├── Resources/            Styles, images, fonts
├── App.xaml, AppShell.xaml, MauiProgram.cs
```

Create a folder only when it contains code. Do not add empty layers.

- A page is exactly one `.xaml` file plus one `.xaml.cs` code-behind. Do not add extra partial
  `.cs` files for a page; move logic to the ViewModel or a helper instead.
- The ViewModels folder is flat; keep feature prefixes in type names (`HomeViewModel`,
  `ListingEditorViewModel`) instead of nested feature folders.
- View-model collaborators live beside the view models; they hold UI state, paging/API
  orchestration, formatting, or local persistence/mapping logic and never call MAUI static APIs.
  Examples: `HomeFilterDraft`, `HomeListingFeed`, `HomeComparisonState`, `HomeAuthSession`,
  `SavedAreaCatalog`, `MapSavedAreaController`, `MapNotificationsController`, `MapAmenitiesController`.

### 3.2 MVVM rules

- ViewModels derive from `ObservableObject` and use `[ObservableProperty]` / `[RelayCommand]`.
- ViewModels must not call static MAUI APIs (`Shell.Current`, `Application.Current`,
  `SecureStorage.Default`, `Connectivity.Current`). Inject an interface instead.
- Pages receive their ViewModel through constructor injection and assign `BindingContext`.
- Every page that uses bindings sets `x:DataType`; every `DataTemplate` sets its own. `XC0022` and
  `XC0025` are build errors. `DirectionsPage` has no bindings, so it sets neither.
- Binding failures and UI state belong to the ViewModel; code-behind only wires lifecycle events.
  Exception: native map rendering and gestures (`MapSearchPage`, `ListingEditorPage` Mapsui) stay
  in code-behind because they drive the map control directly; data still comes from the ViewModel.

### 3.3 Dependency injection

- Pages and ViewModels: `AddTransient`.
- Stateless/shared services (HTTP client, API client, error handler): `AddSingleton`.
- Do not use `AddScoped` in the mobile app.
- Register features through `AddMobileFeatures()` and infrastructure through
  `AddMobileInfrastructure()`; `MauiProgram` only composes them.
- `AppShell` resolves pages through `IServiceProvider` so constructor injection keeps working.

### 3.4 Navigation

- Shell navigation only; no `NavigationPage`.
- Every `ShellContent` has an explicit `Route`.
- Routes are declared in `AppRoutes` (`Constants/`) and registered in the `AppShell` constructor
  when they are not root shell content.
- Pass parameters to the ViewModel with `IQueryAttributable`, not to the page.
- Registration is two-step on the client too: `RegisterPage` starts the challenge and navigates to
  `OtpVerificationPage` with the challenge id and email. After sign-in or a verified registration the
  app calls `INavigationService.GoToRoleRootAsync(role)`:
  Student → `//home`, Landlord → `//my-listings`, Moderator/Admin → `//moderation`.
- `AppShell` shows the `MyListings` tab only for Landlord, the `Moderation` tab only for
  Moderator/Admin, and the `Profile` (`Tài khoản`) tab for every role. It observes
  `AuthService.SessionChanged` and only touches tab visibility on the main thread.
- The Home account button opens the Profile tab when signed in and the login page when signed out.
  `ProfilePage` loads through `IProfileClient` (`GET /api/v1/auth/me`) and shows signed-out and error
  states of its own.
- The Profile tab is role-adaptive and renders API data: Students see their saved personal and
  rental-need details, Landlords see business details, listing counts and reputation, and staff see
  account identity plus the settings entry point. The landlord verification card states that
  identity verification is not supported yet instead of faking statuses. `GET /api/v1/auth/me`
  returns the details in `UserProfileDto.Details`; landlord listing counts (`LandlordStats`) are
  computed from the owner's real listings. Fields the API has not stored yet render as
  "Chưa cập nhật"; only the avatar and the account-settings toggles still live in
  `IProfileDetailsStore` (in-memory, per session).
- `EditProfilePage` (`AppRoutes.EditProfile`) is opened from the Profile tab for Students and
  Landlords. It loads from `GET /api/v1/auth/me`, saves the display name through
  `PUT /api/v1/auth/me` and the role-specific fields through `PUT /api/v1/auth/me/details`
  (`UpdateUserProfileDetailsRequest`); the avatar is chosen from the device gallery via
  `IAvatarPicker`, copied under `FileSystem.AppDataDirectory` and remembered in
  `IProfileDetailsStore`.
- `AccountSettingsPage` (`AppRoutes.AccountSettings`) hosts notification/privacy toggles persisted in
  `IProfileDetailsStore`, placeholder rows for features not shipped yet, and the real sign-out.
- "Phòng yêu thích" opens the Favourites tab, "Tin đăng của tôi" opens My Listings, and "Tin nhắn"
  opens `ChatInboxPage` (`AppRoutes.ChatInbox`) for both Students and Landlords; the remaining
  profile menu entries are coming-soon alerts.
- Listing chat & landlord handoff: `RoomDetailPage` shows a "Hỏi AI" action opening
  `ListingChatPage` (`AppRoutes.ListingChat`) via `INavigationService.GoToListingChatAsync`;
  `ChatInboxPage` (`AppRoutes.ChatInbox`) opens existing conversations via
  `INavigationService.GoToChatConversationAsync`. `ListingChatViewModel` derives `IsLandlordView`
  from the signed-in user's participant role in the loaded conversation (`Conversation.LandlordId == currentUserId`),
  not from the account role, so landlords who ask about another landlord's listing get the exact
  student-side experience expected by the server. `ChatInboxViewModel` lets landlords toggle between
  landlord inquiries (`as_landlord=true`, with handoff-pending filter) and renter inquiries
  (`as_landlord=false`), derives each card's counterpart from the user's role in that conversation,
  and paginates via cursors (`LoadMoreCommand` / `RemainingItemsThreshold`). `ListingChatViewModel`
  loads older message pages via cursor (`LoadOlderMessagesCommand` in the list header).
  `SignalRChatRealtimeClient` (`Services/Chat`) tracks joined conversation groups, re-joins them
  automatically on SignalR reconnect, and raises `Reconnected` for catch-up sync; `AuthService`
  disconnects the singleton realtime client on sign-out and session switch so stale authenticated
  connections never leak across accounts.
- Deposit checkout: `RoomDetailPage` shows a "Đặt cọc giữ chỗ" action only for listings with a
  deposit; it opens `CheckoutPage` (`AppRoutes.Checkout`) through
  `INavigationService.GoToCheckoutAsync`. `CheckoutPage` always uses the real SePay checkout flow:
  it creates a booking via `POST /api/v1/bookings`, stores the signed checkout session in
  `ISePayCheckoutStore`, and opens `SePayPaymentPage` (`AppRoutes.SePayPayment`) via
  `INavigationService.GoToSePayPaymentAsync`, which auto-submits the signed SePay `POST` form in an
  in-app `WebView` so the payer sees the QR/checkout without leaving the app and polls
  `GET /api/v1/bookings/{id}` for terminal status. When SePay redirects back through the return URL
  (carrying the booking id) or polling detects a terminal state, the app opens `BookingDetailPage`
  (`AppRoutes.BookingDetail`, `INavigationService.GoToBookingDetailAsync`), which refreshes through
  `GET /api/v1/bookings/{id}`. Mobile UI copy is kept provider-neutral (avoiding internal gateway
  branding in user-facing labels). While a booking is in `PendingPayment`, `BookingDetailPage` shows
  a "Thanh toán ngay" action that calls `POST /api/v1/bookings/{id}/checkout` to resume SePay
  checkout in `SePayPaymentPage`, and a "Hủy đặt cọc" action that calls
  `POST /api/v1/bookings/{id}/cancel` to cancel the booking and release the room hold immediately.
  Once a booking is `Deposited`, `BookingDetailPage` displays a celebratory "Đặt phòng thành công!"
  panel with a return-to-bookings action, and also allows cancelling the owned deposited booking via
  `POST /api/v1/bookings/{id}/cancel` (releasing the listing hold without real gateway refunds).
- `MyBookingsPage` (`AppRoutes.MyBookings`, `//my-bookings`) is the "Phòng đã đặt cọc" tab for
  users who can browse and reserve rooms. It loads the current renter's booking history through
  `GET /api/v1/bookings`, including pending, deposited, cancelled and expired states, newest first,
  and displays a summary strip alongside status filter pills. Selecting a booking opens
  `BookingDetailPage`; returning to the tab refreshes the list. The underlined link in checkout's
  `active_booking_exists` message switches to this tab through
  `INavigationService.GoToMyBookingsAsync`. Other checkout errors do not show that link.
- In Debug builds, demo deposits (`demo-` `TxnRef`) additionally use
  `POST /api/v1/bookings/demo/{id}/cancel` for simulated refunds: an `IAlertPrompt` confirmation
  precedes the request; the page displays the refunded amount and a return-to-bookings action only
  when the server reports `BookingStatus.Cancelled` and `PaymentStatus.Refunded`. Refreshing or
  reopening the booking preserves this result, and history distinguishes refunded cancellations from
  other cancelled bookings. This does not implement real SePay gateway refunds.
- The SePay checkout page (in-app or browser) finishes on the API (`/api/v1/payments/sepay/return`), which redirects (302) to the app deep link
  `roomtoradar://payment/return?booking_id=..&result=processing|cancelled|invalid`. In the WebView the
  `Navigating` event intercepts that link and `PaymentReturnHandler` (`Services/Payments`) pops the
  payment page and navigates to the booking detail; `App.OnAppLinkRequestReceived` delegates to the
  same handler for browser/cold-start returns. The URL result never marks a payment as successful,
  the booking state always comes from the API. Android registers the scheme with an `[IntentFilter]`
  on `MainActivity`; iOS declares it under `CFBundleURLTypes` in `Info.plist`.

### 3.5 API communication

- All HTTP calls go through `Services/Api` — features never create `HttpClient` themselves.
- Base address: `http://localhost:5080` on Windows/iOS/Mac Catalyst, `http://10.0.2.2:5080` on the
  Android emulator. Android debug builds allow cleartext traffic for local development.
- Request/response types come from `RoomToRentRadar.Shared`.
- `IApiClient` is the aggregate client. Prefer the feature interfaces `IListingsApiClient`,
  `IAuthApiClient`, `ISavedSearchesApiClient`, `INotificationsApiClient`,
  `INearbyAmenitiesClient`, `IBookingPaymentsApiClient` and `IChatApiClient` for the areas a view
  model actually uses; the composition root maps them to the same `ApiClient` singleton (nearby
  amenities, booking payments and chat use their own singleton clients).
- Payment return links (`roomtoradar://payment/return`) are recognized and routed by
  `PaymentReturnHandler` (`Services/Payments`) — both for the in-app WebView interception and for
  `App.OnAppLinkRequestReceived` — so view models never call MAUI statics.
- Nearby amenity results surface as outcome records (`Found` / `NotFound` / `MissingCoordinates` /
  `RateLimited` with `RetryAfter`), never exceptions, so the Room Detail travel/nearby sections can
  render dedicated states. Both Room Detail (listing endpoint) and the map use
  `INearbyAmenitiesClient`; there is no second area-amenity client. `MapSearchPage` debounces
  navigator viewport changes into `MapAmenitiesController`, sending the viewport-derived radius
  (half the screen diagonal in km, clamped to 0.5–5 km by the controller). The controller owns the
  six category chips, the stale/attribution state and the 60-marker cap, and its client timeout
  (45 s) exceeds the server's worst-case provider budget; the page renders the controller's markers
  as `AmenityClusterer` screen-space clusters in Mapsui and formats distances with
  `AmenityDistanceFormatter`.
- Failures are reported through `IErrorHandler`; do not show alerts from ViewModels.
- `AuthService` owns the session: it stores the token and role through `ITokenStore`
  (`AppUserRole`), exposes `CurrentRole` and `CurrentDisplayName`, and raises `SessionChanged`. ViewModels
  read the role from the service, never from secure storage directly. Sessions stored before roles
  existed are treated as Student. After a profile rename `EditProfileViewModel` calls
  `UpdateCurrentDisplayName` so the cached name stays in sync; the Profile tab also refreshes it on load.

### 3.6 Theming and layout

- Colors, styles and theme resources live in `Resources/Styles` and are consumed with
  `DynamicResource` where theme switching must apply.
- Never call `MergedDictionaries.Clear()`.
- Use .NET 10 `SafeAreaEdges`; do not use legacy `ios:Page.UseSafeArea`.
- Keep the light/dark toggle in the Shell flyout footer working.

## 4. Backend (`backend/`)

### 4.1 Structure

```text
backend/
├── RoomToRentRadar.Domain/            Entities and domain enums; references Shared only
├── RoomToRentRadar.Ports/             Ports and use-case models; references Domain + Shared
│   ├── Inbound/                       Use-case interfaces (IListingsUseCase, IModerationActionsUseCase, ...)
│   ├── Outbound/Repositories/         Repository and IUnitOfWork ports
│   ├── Outbound/Services/             External service ports (IPhotoStorage, IPasswordHasher, ...)
│   └── Models/<Area>/                 Commands, queries, result records, error codes and validation limits
├── RoomToRentRadar.UseCases/          Application services; references Ports only
├── RoomToRentRadar.SqliteDataAccess/  EF Core adapter: AppDbContext, configurations, migrations,
│                                      repositories, seeding; references Domain + Ports + Shared
├── RoomToRentRadar.Infrastructure/    External adapters: photo storage/processing, tokens, routing,
│                                      background worker; references Ports + Shared
└── RoomToRentRadar.Api/               Inbound HTTP adapter + composition root
    ├── Features/<Feature>/            Controllers, request validators, ProblemDetails factories
    ├── Configuration/                 MVC/JSON, OpenAPI, CORS and reverse-proxy extensions
    └── Program.cs
```

Dependency rule: `Api → UseCases → Ports ← SqliteDataAccess / Infrastructure`, and everything may
reference `Domain` and `Shared`. `Ports` and `UseCases` must never reference ASP.NET Core, EF Core,
SQLite or the adapter projects. The API references all projects because it hosts the composition
root (`AddDataAccess`, `AddUseCases`, `AddInfrastructure`).

- `Program.cs` stays a composition root; keep feature registration in the extension methods above.
- Never return EF entities from endpoints. Use DTOs from `RoomToRentRadar.Shared`.
- Controllers that require a caller read it with `User.GetUserId()` / `User.GetDisplayName()`
  from `Features/Auth/ClaimsPrincipalExtensions`; optional-auth endpoints validate the claim
  themselves. Map failures with `ToProblemResult()` from
  `Configuration/ProblemDetailsResultExtensions`; feature-specific problem factories stay in
  `Features/<Feature>`.
- HTTP-only types (`ProblemDetails`, `IFormFile`, status codes) stay in the API. Use cases report
  failure with `UseCaseResult<T>`/`ApplicationError` or a feature result record carrying a stable
  error code; the controller maps that code to the same `ProblemDetails` contract as before.
- Business rules (ownership checks, status transitions, paging decisions) live in `UseCases`.
  Repositories own EF queries, `ExecuteUpdateAsync` conditional updates and include graphs.
- Use-case services stay orchestrators; focused collaborators such as `ListingPhotoWriter` and
  `ManagedListingMapper` live in `UseCases`. The writer is registered as `IListingPhotoWriter` in
  `AddUseCases`; `ManagedListingMapper` is a static mapper and is not registered.
- Validation limits (max lengths, upload caps) live once in `Ports/Models/<Area>` (for example
  `ListingLimits`, `PhotoUploadLimits`) and are shared by API validators and EF configurations.
  When the mobile client needs the same rules, they live in `Shared/<Area>` instead because the
  app cannot reference `Ports`: `Shared/Listings/ListingPhotoRules` feeds `PhotoUploadLimits` and
  the mobile validators, and `Shared/Auth/AccountRules` plus `Shared/Profile/ProfileLimits` are
  shared by the API validators, EF configurations and the mobile forms.
- Multi-write operations use `IUnitOfWork.BeginTransactionAsync`; the port exposes
  `CommitAsync` and async disposal so use cases stay storage-agnostic.

### 4.2 Adding a backend feature

1. `Ports`: add the inbound interface, the outbound repository/service interfaces and the request
   and result models for the feature.
2. `UseCases`: implement the inbound interface. Depend only on outbound ports; keep EF and HTTP out.
3. Adapters: implement repositories in `SqliteDataAccess` and external calls in `Infrastructure`.
4. `Api`: add the controller, request validator and problem factory under `Features/<Feature>`;
   register repositories in `AddDataAccess`, use cases in `AddUseCases` and adapters in
   `AddInfrastructure` (or a feature extension).
5. Cover the HTTP contract (status codes, problem `code` values, payload shape) with integration tests.

### 4.3 API rules

- MVC controllers with `[ApiController]` and attribute routing. Do not mix with Minimal APIs per feature.
- Errors use RFC 9457 `ProblemDetails` with a stable `code` extension.
- Validation happens at the boundary; invalid input produces 400 with `ProblemDetails`.
- OpenAPI is generated by the built-in .NET 10 support; Swagger UI is only a viewer.
- Schema changes use EF Core migrations. Never use `EnsureCreated`.
- Development startup applies migrations and seeds sample data; this is a documented exception.

### 4.4 Authentication, roles and authorization

- Roles are `student`, `landlord`, `moderator` and `admin`. The `UserRole` enum and its
  `UserRoleWire` values live once in `Shared/Auth` (like `ListingStatus`); the `users` CHECK
  constraint, EF converters, the token role claim, `AccountRules` and the mobile `AppUserRoleWire`
  all derive from that single source.
- Registration is a two-step, email-verified flow for `student` and `landlord` only; moderator and
  admin accounts are provisioned out of band. `POST /api/v1/auth/register` validates email
  format/length, display name length and a password of 8-128 characters containing letters and
  digits (`RegistrationValidator`/`AccountRules`), hashes the password, generates a 6-digit OTP,
  stores both hashes in a `registration_challenges` row (10-minute lifetime, 5 attempts) and emails
  the code. A new registration for the same email first deletes that email's previous challenge, and
  expired challenge rows are pruned on the same path. It returns 202 with `RegisterChallengeResponse`;
  duplicate emails return 409 `email_already_registered`, including a concurrent insert caught by the
  unique-index handling, and a failed email hand-off returns 502 `email_delivery_failed` after the
  challenge is removed.
- `POST /api/v1/auth/register/verify` checks the challenge and OTP, creates the user, starts a
  session and returns `LoginResponse` so the client can redirect by role. Wrong codes consume an
  attempt atomically in the repository (`UPDATE ... WHERE attempt_count < 5`), so parallel
  submissions cannot exceed the cap. Unknown/expired challenges return 400 `invalid_otp_challenge`,
  a wrong code returns 400 `invalid_otp` with an `attempts_remaining` extension, exhaustion returns
  429 `otp_attempts_exceeded`, and an email that was registered in the meantime returns 409 after
  the challenge is deleted. The user insert, session insert and challenge delete run in one
  transaction. The challenge row stores only PBKDF2 hashes of the password and OTP.
- Email delivery goes through the `IEmailSender` port. `Auth:Email:Smtp` configures host, port,
  STARTTLS, timeout (default 8s, kept below the mobile client's 15s), credentials and from-address
  (`System.Net.Mail`, no extra package); outside Development a missing host fails startup, and so
  does STARTTLS disabled together with credentials. Development without SMTP falls back to
  `FileEmailSender`, writing `.eml` files under `<ContentRoot>/outbox` (gitignored) and logging only
  the path — never the OTP.
- `POST /api/v1/auth/login` issues an HS256-signed JWT access token (7-day expiry) carrying the user
  id, email, display name and role claims. The JwtBearer handler validates signature, issuer,
  audience and lifetime on every request. Each token is bound to a server-side `auth_sessions` row
  (stored as a SHA-256 hash) that is checked after signature validation, so logout still revokes
  access immediately.
- The signing key comes from `Auth:Token:SigningKey` (user-secrets or the
  `Auth__Token__SigningKey` environment variable). Missing keys fail startup outside Development;
  Development falls back to a per-process key.
- Passwords are stored as PBKDF2-SHA256 (100k iterations, 16-byte salt, fixed-time comparison)
  through `IPasswordHasher`.
- `POST /api/v1/auth/register` and `/login` share a fixed-window per-IP rate limit
  (`Auth:RateLimitPerMinute`, default 10); `/register/verify` has its own bucket
  (`Auth:VerifyRateLimitPerMinute`, default 20) so code retries do not consume the login/register
  budget. Exceeded requests answer 429 `auth_rate_limited` with a `Retry-After` header.
- Migration `AddStudentAndLandlordRoles` replaces the legacy `user` role: accounts that own at least
  one listing become `landlord` (they keep access to listing management and photo upload), all other
  legacy accounts become `student`. The `Down` migration merges both roles back to `user`.
- Authorization policies live in `Features/Auth/AuthPolicies.cs` and rely on the role claim issued by
  the JWT handler. `Landlord` guards listing management (`api/v1/listings` create/read/update/publish/unpublish/delete)
  and photo upload; `ModeratorOrAdmin` guards `api/v1/moderation/*`. Rejected calls return 401/403
  with a `ProblemDetails` `code`.
- The mobile moderation queue uses `GET /api/v1/moderation/listings?status=pending_review`
  (cursor paginated) and `POST /api/v1/moderation/listings/{id}/approve`.
- `GET /api/v1/auth/me` returns the signed-in account as `UserProfileDto` (user id, email, display
  name, role, created at), including `Details` (`UserProfileDetailsDto`) when the account has saved
  profile details and `LandlordStats` (`LandlordProfileStatsDto`: total, published and pending-review
  listing counts) for landlords. `PUT /api/v1/auth/me` updates only the display name, trimmed and
  validated with `AccountRules` (required, at most 120 characters). All three endpoints require
  `[Authorize]`: missing/invalid tokens return 401, an invalid name returns 400
  `invalid_display_name`, and a token whose user row no longer exists returns 404
  `profile_not_found`.
- `PUT /api/v1/auth/me/details` upserts the signed-in Student's or Landlord's profile details into
  `user_profiles` (one row per user, shared by both roles; role-irrelevant fields are cleared by the
  use case). `ProfileDetailsValidator` normalizes whitespace, validates the phone with
  `ProfileLimits` (shared with the mobile form validators), an optional past-only date of birth, an
  optional gender from `ProfileLimits.GenderOptions`, and per-field maximum lengths; violations
  return 400 `invalid_profile_field` with a `field` extension. Staff roles receive 403 `forbidden`.
  Landlord counts in `GET /auth/me` come from `IListingManagementRepository.GetOwnerListingCountsAsync`
  and are never queried for other roles.

### 4.5 Nearby amenities discovery

- Two public endpoints: `GET /api/v1/listings/{listingId:guid}/nearby-amenities` (all categories,
  planned per default radius) and `GET /api/v1/amenities/nearby?lat=&lng=&radius_km=&categories=`
  (one radius for the requested categories). Both return `NearbyAmenitiesDto`
  (`Shared/Nearby`): `fetchedAtUtc`, `stale`, `unavailable`, provider `attribution` and category
  groups; groups exist only for categories with items, each capped at `NearbyLimits.MaxPerGroup`.
- `NearbyAmenitiesService` (UseCases) owns the caching semantics. Requests are bucketed into
  geohash-7 cells (`Shared/Nearby/GeohashCell`, ~153 m); the provider is queried at the cell centre
  and distances are recomputed from the actual anchor at serve time, so neighbouring anchors share
  one cache row. The row key is the cell + radius + sorted category wire codes + provider code.
  Radius-based plans (one per default radius) run in parallel, so the response budget is the
  slowest provider call, not their sum. `unavailable=true` reports provider failures only: at
  least one plan failed with nothing served. A successful search with zero matches is a legitimate
  empty area — cacheable like any result — and answers `unavailable=false` with empty groups.
- Cache lifecycle: fresh rows (`expiresAtUtc > now`) are served without a provider call; expired
  rows within `staleUntilUtc` are still served with `stale=true` when the provider fails; past that
  they are reported `unavailable`. A 60 s in-memory negative marker (same key, `Size = 1`) prevents
  retry storms, and `DeleteExpiredAsync` prunes rows older than the stale grace only when a refresh
  was attempted. Concurrent refreshes of one key are serialised with a static per-key semaphore
  (single-flight, same pattern as travel estimates).
- The cache table `nearby_amenities_cache` is mapped by `NearbyAmenitiesCacheEntry` in
  `SqliteDataAccess/Entities`, deliberately not in `Domain`: the row is a persistence-only cache and
  never crosses the SQLite adapter. `INearbyAmenitiesCacheRepository` is its port.
- `GooglePlacesProvider` (Infrastructure) calls Places API (New) `POST v1/places:searchNearby` with
  the key in `X-Goog-Api-Key` and a field mask; it returns `null` on any failure so the service
  falls back to cache. `PlacesQuotaGuard` bounds calls with a sliding one-minute window and a UTC
  daily budget; the guard is per process, which is correct for the single-instance deployment the
  project targets.
- `OsmPlacesProvider` (Infrastructure) is the keyless alternative: it posts an Overpass QL query to
  the configured Overpass interpreter and translates OSM tags into the Google Places type strings
  `PlacesTypeMapper` already understands (the public `TagMappings` list is drift-tested against the
  mapper). Only categories in the request are queried, elements without coordinates, name or a
  recognised tag are dropped, and OSM has no rating. The output is capped at 300 elements with a
  quadtile sort (`out center tags qt 300;`) so dense areas cannot blow up the response. An HTTP 200
  payload carrying an Overpass `remark` (runtime error) or missing the `elements` array is a
  failure, not an empty result — only a genuine `elements: []` is cacheable. The provider returns
  `null` on any failure and never touches `PlacesQuotaGuard` (Overpass is free).
- Provider selection lives in `PlacesProviderSelector` (Infrastructure): `Provider=google` forces
  Google, `Provider=osm` forces Overpass, `auto` (default) picks Google only when a Places API key
  is configured. `IPlacesProvider` exposes `ProviderKey` and `Attribution`; the cache key carries
  the provider code (`nearby:{provider}:{geohash}:{radius}:{categories}`), so switching providers
  cannot serve the other provider's rows.
- Configuration: everything binds the `NearbyPlaces` section. `NearbyOptions` (Ports) keeps only
  cross-provider settings: `Provider`, `CacheTtlDays`, `StaleGraceHours`, `RateLimitPerMinute`,
  `DailyCallBudget`, `Attribution` (Google) and `OsmAttribution`. Provider-specific options live in
  Infrastructure — `GooglePlacesOptions` (`PlacesApiKey`, `PlacesApiBaseUrl`, default
  `https://places.googleapis.com/`) and `OsmOverpassOptions` (`OverpassApiBaseUrl`, default
  `https://maps.mail.ru/osm/tools/overpass/api/interpreter`); both URLs are validated at startup
  (`AddInfrastructure` throws on a malformed URI). `PlacesApiKey` comes from user-secrets or
  `NearbyPlaces__PlacesApiKey`; startup logs a warning when the resolved provider is Google and the
  key is blank, otherwise it logs the resolved provider and Overpass endpoint.
- Both endpoints use the fixed-window `nearby` rate-limit policy (per `ClaimTypes.NameIdentifier`
  when authenticated, otherwise per client IP; `RateLimitPerMinute`). Exceeded requests answer 429
  `nearby_rate_limited` with `Retry-After`; validation errors use `nearby_coordinates_missing`,
  `nearby_invalid_radius` and `nearby_invalid_categories`, and the listing endpoint reuses
  `listing_not_found` for unpublished or unknown listings.

### 4.6 Deposit payments (SePay Payment Gateway and development simulation)

- Development-only Visa demo: authenticated, rate-limited `POST /api/v1/bookings/demo` accepts
  `CreateBookingRequest` and returns 201 `DepositCheckoutDto` with an empty `PaymentUrl` and `null`
  `CheckoutFields`.
  The host rejects this endpoint with 404 outside Development. It preserves the normal listing,
  ownership, deposit and reservation checks, but requires no SePay credentials or external calls.
  One repository save atomically creates a deposited booking and succeeded payment with timestamps
  and a `demo-` transaction reference; it cannot settle an existing real payment. No real money is
  transferred, no card data is accepted, and no landlord payment notifications are sent. Demo
  bookings reserve rooms in the development database, so repeated payment attempts receive the
  existing active-booking conflict rather than creating a second deposit.
- Development-only `POST /api/v1/bookings/demo/{id:guid}/cancel` returns the updated
  `BookingDetailDto` for the authenticated renter. A successful demo deposit transitions atomically
  to booking `Cancelled` and payment `Refunded`, releasing the active-booking guard so the room can
  be reserved again. Original transaction references and payment timestamps remain unchanged;
  booking `ClosedAt` records cancellation. Repeated requests return the same refunded result.
  Missing/other-renter bookings return 404 `booking_not_found`; real payments and ineligible states
  return 409 `booking_cancellation_not_allowed`. The endpoint is unavailable outside Development,
  accepts no card data, and makes no gateway transfers or landlord notifications.

- `GET /api/v1/bookings` returns a `BookingDetailDto` array for the authenticated renter, ordered
  by creation time descending with booking id as a stable tie-breaker. It includes every booking
  state and the latest payment details; an empty history returns `[]`. The renter id always comes
  from the authenticated identity, never from request parameters.
- Endpoints: `POST /api/v1/bookings` (authenticated renter) reserves an approved available listing
  with a positive deposit and returns `DepositCheckoutDto` (booking id, payment id, unique `TxnRef`,
  deposit amount in VND, SePay checkout `PaymentUrl`, signed `CheckoutFields` dictionary, expiry);
  `POST /api/v1/bookings/{id:guid}/checkout` rebuilds the signed SePay `DepositCheckoutDto` for an
  owned unexpired `PendingPayment` booking (404 `booking_not_found`, 409 `booking_not_payable` /
  `booking_expired`, 503 `payment_provider_unavailable`);
  `POST /api/v1/bookings/{id:guid}/cancel` (`IBookingPaymentsUseCase.CancelBookingAsync`) cancels
  an owned `PendingPayment` or `Deposited` booking in all environments, releasing the listing hold
  immediately (marking pending payments `Failed` and leaving succeeded payments unchanged; 404
  `booking_not_found`, 409 `booking_cancellation_not_allowed`);
  `GET /api/v1/bookings/{id:guid}` (rate-limited via `PaymentsReadRateLimitPolicy`, default 60/min
  per user) returns `BookingDetailDto` to the renter (404 `booking_not_found`) and, for non-demo
  `PendingPayment` bookings, performs best-effort active server-to-server verification against
  SePay's `GET /v1/order/detail/{txnRef}` API (subject to a 3-second per-booking cooldown) to
  transition captured orders to `Deposited` immediately.
  `GET /api/v1/payments/sepay/return` (IP rate-limited via `PaymentsCallbackRateLimitPolicy`,
  default 120/min) verifies booking existence, performs the same best-effort server-to-server SePay
  Order Detail verification (`GET /v1/order/detail/{txnRef}`) when `result=success` (never trusting
  the query string alone), and redirects (302) to the app deep link with `result=processing`
  (`success`), `result=cancelled` (`cancel`), or `result=invalid` (`error` or unknown booking).
  `POST /api/v1/payments/sepay/ipn` (IP rate-limited via `PaymentsCallbackRateLimitPolicy`, 64 KiB
  body limit) is the primary state-changing webhook callback: it verifies the `X-Secret-Key` header
  against the dedicated `Payments:SePay:IpnSecretKey` in constant time **before** reading the body
  (401 `invalid_payment_secret` when missing/invalid), parses the SePay JSON webhook (400
  `invalid_payment_payload` when malformed), and answers 200 `{ success: true, status, message }`
  across `confirmed`, `already_confirmed`, `paid_after_terminal` (paid IPN received after the
  booking/payment already reached a terminal non-succeeded state, logged for manual reconciliation),
  `order_not_found`, `amount_mismatch`, and `ignored`.
  Callbacks are rejected with 400 `invalid_payment_callback` unless the request is HTTPS or the host
  is Development.
- States: `BookingStatus` = `PendingPayment` → `Deposited` | `Cancelled` | `Expired`;
  `PaymentStatus` = `Pending` → `Succeeded` | `Failed` | `Expired`, with successful demo payments
  additionally eligible for `Succeeded` → `Refunded` and their booking `Deposited` → `Cancelled`.
  `Refunded` is terminal for gateway callbacks. A migration extends the payment status CHECK
  constraint to include `refunded`. This migration cannot be downgraded; recovery requires a verified
  pre-migration backup to avoid rewriting refund audit records. Each booking/payment transition is atomic and conditional;
  gateway success also notifies the
  renter and the landlord, failure/expiry notifies the renter, and expiry releases the hold. A retry
  creates a new booking with a new `TxnRef`.
- Guard rails: every booking records an expiry (`Payments:HoldMinutes`, default 15) enforced by a
  CHECK constraint; the filtered unique index `ux_bookings_listing_id_active` (`status IN
  ('pending_payment','deposited')`) guarantees one active booking per room, so a concurrent second
  checkout fails with 409 `listing_already_reserved`. A renter with an active booking for the same
  listing gets 409 `active_booking_exists`. Other checkout failures: 404 `listing_not_found`, 409
  `listing_not_available`, 409 `deposit_not_available`, 422 `self_booking_not_allowed`, 503
  `payment_provider_unavailable`; an empty listing id is 400 `invalid_listing_id`.
  `PaymentExpiryWorker` (Infrastructure) sweeps due bookings every
  `Payments:ExpirySweepIntervalMinutes` (default 1, batch `ExpirySweepBatchSize`) through
  `IPaymentExpiryUseCase`; `Payments:WorkerEnabled=false` disables it.
- SePay signing & IPN verification (`Infrastructure/Payments`): checkout fields use SePay's exact
  canonical `signedFields` order (`order_amount`, `merchant`, `currency=VND`, `operation=PURCHASE`,
  `order_description`, `order_invoice_number`, `customer_id`, `payment_method`, `success_url`,
  `error_url`, `cancel_url`, omitting null/empty values), formatted as `key=value` without URL
  encoding, joined with `,`, and signed with Base64 HMAC-SHA256 using `SecretKey`. Credentials come
  from `Payments:SePay` (`Environment` default `sandbox`, `MerchantId`, `SecretKey`, dedicated
  `IpnSecretKey`, `PaymentMethod` default empty,
  `ReturnBaseUrl`, `AppReturnUrl` default `roomtoradar://payment/return`) via user-secrets or
  `Payments__SePay__*` environment variables;
  missing credentials fail startup outside Development, and Development checkout answers 503
  `payment_provider_unavailable`. Secrets, signatures and payer data are never logged — only
  booking/payment ids and resulting states.
- `POST /api/v1/bookings` uses the fixed-window `payments` rate-limit policy per user claim (per IP
  when unauthenticated, `Payments:RateLimitPerMinute` default 10); exceeded requests answer 429
  `payment_rate_limited` with `Retry-After`.
- Migration `AddBookingsAndPayments` creates `bookings` and `payments` and makes
  `notifications.saved_search_id` nullable so payment notifications can omit the saved search.

### 4.7 Listing chat & AI-first landlord handoff

- Endpoints (`Features/Chat/ChatController`, all `[Authorize]`):
  - `POST /api/v1/listings/{listingId:guid}/chat` — gets or creates the `(listing_id, student_id)`
    conversation with an initial AI welcome message (404 `listing_not_found`, 409
    `listing_unavailable`, 422 `cannot_chat_own_listing`). Concurrent creation races on
    `ux_chat_conversations_listing_student` are handled by `IChatRepository.TryCreateConversationAsync`,
    which detaches entities on unique-constraint violations so the use case reloads and returns the
    winning conversation instead of failing with 500.
  - `GET /api/v1/chat/conversations?as_landlord=&status=&listing_id=&cursor=&limit=` — cursor-paginated
    inbox ordered by `LastMessageAt DESC, Id DESC`.
  - `GET /api/v1/chat/conversations/{id:guid}` and
    `GET /api/v1/chat/conversations/{id:guid}/messages?cursor=&limit=` — participant-checked detail
    and cursor-paginated message history (returned chronologically oldest-to-newest per page;
    `nextCursor` fetches older history).
  - `POST /api/v1/chat/conversations/{id:guid}/messages` — participant-checked, fixed-window
    rate-limited per user via `ChatRateLimitPolicy` (`ChatAi:RateLimitPerMinute`, default 20; 429
    `chat_rate_limited` with `Retry-After`). Validates message length (`1..1000`), transitions a
    landlord reply to `LandlordActive`, and invokes AI for non-landlord messages while `AiActive`,
    `HandoffPending`, or when `@AI` is mentioned.
  - `POST /api/v1/chat/conversations/{id:guid}/handoff` — student-only handoff request
    (`reason <= 300`) and `POST /api/v1/chat/conversations/{id:guid}/close` — participant close.
- Use-case decomposition (`UseCases/Chat`): `ListingChatService` (`IChatUseCase`) delegates queries
  to `IListingChatQueryService` (`ListingChatQueryService`), AI orchestration to
  `IListingChatAiOrchestrator` (`ListingChatAiOrchestrator`), DTO/context mapping to `ChatDtoMapper`,
  and length/fallback normalization to `ChatTextSanitizer` (clamping AI replies to `<= 1000`,
  handoff reasons to `<= 300`, and sender names to `<= 120` before persistence so DB CHECK
  constraints can never fail with 500).
- AI adapter (`Infrastructure/Chat/GeminiListingChatResponder`): calls Gemini `generateContent`
  passing `ChatAi:GeminiApiKey` in the `x-goog-api-key` header (never in the query string), enforces
  `ChatAi:TimeoutSeconds` in both HTTP resilience options and a per-call timeout token, and falls
  back to deterministic DB-grounded replies when the key is blank, Gemini errors, or the request
  times out.
- Realtime (`Features/Chat/ChatHub`, `SignalRChatRealtimeNotifier`): SignalR hub at `/hubs/chat`
  authenticates via Bearer token (or `access_token` query string for WebSockets), adds every
  connected user to `user:{userId}`, and verifies conversation participation on
  `JoinConversationAsync`. Every saved message broadcasts `MessageReceived` to `conv:{id}` AND
  `ConversationUpdated` to `conv:{id}` plus both participant user groups so inboxes update on
  regular messages, not only status transitions.
- Migration `AddListingChat` creates `chat_conversations` and `chat_messages` with unique index
  `ux_chat_conversations_listing_student` and CHECK constraints on status, sender role, message
  content length (`1..1000`) and handoff reason length (`<= 300`).

## 5. Testing

- NUnit 4 with `NUnit3TestAdapter` in all test projects. Do not add xUnit.
- Test method names: `Method_Scenario_ExpectedBehavior`.
- Arrange/Act/Assert in every test.
- Mobile ViewModel tests use fakes for the API interfaces they need (often `IApiClient`) and
  `IErrorHandler`; no Moq unless approved.
- API tests use `WebApplicationFactory<Program>` with SQLite in-memory; never mock `DbContext`.
- Every behavior change needs a test. Run the relevant suite before handing work over.

## 6. Conventions

- File-scoped namespaces, nullable enabled, async methods end with `Async`.
- Never use `.Result` / `.Wait()`; pass `CancellationToken` through I/O calls.
- Never commit secrets, connection strings, tokens or personal data.
- Local configuration uses user-secrets or environment variables.
- Do not add NuGet packages without justification.

## 7. Git and review

- `main` is protected. Work happens on feature branches and merges through a pull request.
- Commits follow Conventional Commits and contain one logical change.
- AI agents never commit, push, or open pull requests. Only the human user does.
- Out-of-scope edits are not allowed: change only what the current task requires.

## 8. Definition of done

- `dotnet build` succeeds with no new warnings.
- Relevant unit/integration tests pass.
- The feature is manually verified (app runs, API responds) or the limitation is reported.
- Documentation is updated when structure or contracts change.
