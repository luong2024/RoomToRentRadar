# System Architecture — RoomToRentRadar

<!--
CONTEXT NOTE (2026-11-12): §3 describes the TARGET solution; §10 lists what exists today. Client.Adapters already exists
(PR #22: Abstractions, Http, Session, Mocks); Caching/ and Realtime/ are still to be added. Localization design: §7.6.
-->

| Field | Value |
|---|---|
| Status | Draft v1.0 — 2026-11-11 |
| Decisions | [adr/](adr/index.md) (ADR-001 … ADR-016) |
| Hard rules | `.agents/GUARDRAILS.md` (this document explains *how*; GUARDRAILS is the enforcement checklist) |

> **For AI agents:** §3 is the authoritative **project/folder map** and §4 the dependency rule. Put new code only where §3 says. If a file has no obvious home, stop and ask.

---

## 1. System context (C4 level 1)

```mermaid
flowchart LR
  Student([Student / Guest]) -->|uses| App[RoomToRentRadar mobile app<br/>.NET MAUI 10]
  Landlord([Landlord]) -->|uses| App
  Admin([Admin]) -->|uses| App
  App -->|HTTPS REST + SignalR| API[RoomToRentRadar API<br/>ASP.NET Core 10]
  App -->|map tiles| Tiles[OpenStreetMap tile server]
  App -->|OIDC login| SSO[ICTU SSO<br/>Google OIDC, domain ictu.edu.vn]
  API -->|push| FCM[Firebase Cloud Messaging]
  FCM -->|notifications| App
  API -->|directions| ORS[OpenRouteService]
  API -->|verify id_token| SSO
  API -->|locally signed checkout form, order lookup| SePay[SePay Payment Gateway Sandbox]
  SePay -->|IPN via Microsoft Dev Tunnels HTTPS| API
```

## 2. Containers (C4 level 2)

| Container | Technology | Responsibility |
|---|---|---|
| Mobile app | .NET MAUI 10, CommunityToolkit.Mvvm, Mapsui, SQLite cache | UI, navigation, offline cache, device features (secure storage, share, dialer, location, push token). |
| API | ASP.NET Core 10 controllers, JWT bearer, SignalR hub, BackgroundServices | Business use cases, auth/RBAC, moderation, search, alerts, chat, payments, media serving. |
| Database | SQLite file (`roomtorentradar.db`, WAL) | All server data ([erd.md](erd.md)). |
| Media store | Local disk folder behind `IPhotoStoragePort` | Photo originals + medium/thumb renditions ([ADR-008](adr/adr-008-media-storage-and-360-viewer.md); T03.3 2026-12-03 amendment). |
| Demo hosting | Team laptop + Microsoft Dev Tunnels (HTTPS for physical phones) | No public server in course scope; Docker/Caddy/VM is a documented upgrade path only ([ADR-013](adr/adr-013-hosting-and-environments.md)). |

## 3. Solution structure (target)

Projects marked **new** do not exist yet; ⚠ marks drift to fix.

```
RoomToRentRadar.slnx
├── 1. Core Hexagon
│   ├── RoomToRentRadar.Domain/              net10.0 · pure C#
│   │   ├── Aggregates/        User, Room, SavedSearch, ListingReport, PaymentOrder (owns PaymentAttempt)   (have Version/ConcurrencyToken — erd.md §3)
│   │   ├── Entities/          RefreshTokenSession, AuditLogEntry, RoomPhoto, Favourite, Conversation, Message, Notification, DeviceRegistration, Campus, PaymentWebhookEvent, ...
│   │   ├── ValueObjects/      EmailAddress, Money, GeoPoint, GeoPolygon, Address, Utilities, HouseRules, SearchCriteria
│   │   ├── Enums/             UserRole, AuthProvider, RoomType, ListingStatus, Amenity, SafetyFeature, ReportReason, PaymentOrderStatus, PaymentAttemptStatus, PaymentPurposeType, PaymentProvider, PaymentReviewResolutionAction, ...
│   │   ├── Events/            ListingPublished, MessageSent, ...
│   │   ├── Services/          HaversineDistanceCalculator, PolygonContainment, SafetyScoreCalculator, SimilarRoomsPolicy
│   │   ├── Specifications/    ISpecification<T>, RoomMatchesCriteriaSpecification, ...
│   │   ├── Exceptions/        DomainValidationException, EntityNotFoundException, InvalidStateTransitionException, ...
│   │   └── Primitives/        IClock (time abstraction), Guard helpers
│   ├── RoomToRentRadar.Ports/               net10.0 · interfaces + DTOs
│   │   ├── Contracts/Requests/<Feature>/    *Request records (input whitelist)
│   │   ├── Contracts/Responses/<Feature>/   *Dto records (output projection)
│   │   ├── Contracts/Common/                PagedResult<T>, CursorPage<T>, ProblemCodes
│   │   ├── Inbound/UseCases/<Feature>/      I*UseCase (1 method ExecuteAsync)
│   │   └── Outbound/{Repositories,ExternalServices,Caching}/   I*Repository, I*Port
│   └── RoomToRentRadar.Application/         net10.0 · use cases
│       ├── UseCases/<Feature>/  *UseCase (Auth, Audit, Campuses, Rooms, Listings, Media, Favourites,
│       │                        SavedSearches, Alerts, TravelTime, Compare, HouseRules, Reports, Moderation, Chat, Notifications, Payments)
│       ├── Mappers/
│       └── DependencyInjection.cs   AddApplicationServices()
├── 2. Driven Adapters & Persistence
│   ├── RoomToRentRadar.Datastore.Sqlite/    net10.0 · the only datastore (ADR-002)
│   │   ├── Context/ (SqliteDbContext, MigrationRunner)   Migrations/ (NNN_name.sql)   Seed/ (campuses, demo data)
│   │   ├── Tables/ (row records)   Repositories/ (Sqlite*Repository incl. SqlitePaymentOrderRepository, SqlitePaymentWebhookEventRepository)
│   │   └── DependencyInjection.cs   AddSqliteDatastore()
│   ├── RoomToRentRadar.Datastore.CosmosDb/  frozen (ADR-002)
│   └── RoomToRentRadar.Infrastructure/      net10.0 · non-DB driven adapters (server side)
│       ├── Adapters/Security/   JWT, PBKDF2, ICTU SSO verifier, security audit logger
│       ├── Adapters/Routing/    OpenRouteServiceTravelTimeAdapter, OpenRouteServiceDirectionsAdapter
│       ├── Adapters/Push/       FcmPushNotificationAdapter                 (new folder)
│       ├── Adapters/Media/      LocalDiskPhotoStorageAdapter, SkiaImageProcessorAdapter (+ ByteLevelImageProcessorAdapter strip helper)
│       ├── Adapters/Payments/   SepayPaymentGatewayAdapter, MockPaymentProviderAdapter (Development/CI only)
│       ├── Adapters/Mocks/      Mock* + InMemory* (tests/Development only)
│       └── DependencyInjection.cs   AddInfrastructure()
├── 3. Driving Adapters
│   ├── RoomToRentRadar.Api/                 ASP.NET Core · composition root (server)
│   │   ├── Controllers/  (one per resource group, see openapi tags)   PaymentsController, PaymentCheckoutLauncherController, SepayWebhookController (new)
│   │   ├── Hubs/         ChatHub, SignalRRealtimeNotifierAdapter       (new)
│   │   ├── BackgroundJobs/ AlertMatcherService, PhotoCleanupService, PaymentReconciliationService     (new)
│   │   ├── Middlewares/  ProblemDetails (errorCode), AuditLogging
│   │   ├── Authorization/ policies, ClaimsPrincipal extensions
│   │   └── Program.cs
│   ├── RoomToRentRadar.Client.Adapters/     net10.0 · exists since PR #22 (Abstractions, Http, Session, Mocks) — add Caching/, Realtime/ (ADR-003)
│   │   ├── Abstractions/  I*Gateway (+ ApiOperationAttribute), ISessionStore, ICacheStore, IConnectivity, IPushTokenProvider; payment (new): IPaymentGateway, ILandlordPaymentGateway, IAdminPaymentGateway
│   │   ├── Http/          Http*Gateway, AuthTokenHandler, ApiJsonContext (source-gen), ApiOptions; payment (new): HttpPaymentGateway, HttpLandlordPaymentGateway, HttpAdminPaymentGateway
│   │   ├── Mocks/         Mock* gateways — enabled only via ApiOptions.UseMocks, blocked in Release by MockGuard; payment (new): MockPaymentGateway, MockLandlordPaymentGateway, MockAdminPaymentGateway
│   │   ├── Caching/       SqliteCacheStore, Cached*Gateway decorators, PendingOperationQueue
│   │   ├── Realtime/      SignalRChatConnection
│   │   └── DependencyInjection.cs   AddClientAdapters(ApiOptions)
│   └── RoomToRentRadar/                     .NET MAUI app · composition root (client)
│       ├── Pages/<Area>/        *Page.xaml (+ Pages/Controls/ reusable views)
│       ├── PageModels/<Area>/   *PageModel (CommunityToolkit.Mvvm)
│       ├── Converters/  Behaviors/   Resources/{Styles,Fonts,Images,Raw(pannellum)}
│       ├── DeviceAdapters/      MauiSecureSessionStore, MauiConnectivity, MauiPushTokenProvider, MauiShareService
│       ├── AppShell.xaml(.cs)   App.xaml(.cs)   MauiProgram.cs
│       └── ⚠ Data/, Models/, Utilities/, template Pages/PageModels → delete (MAUI template leftovers)
└── 4. Quality Assurance
    ├── RoomToRentRadarUnitTests/     NUnit 4 + NSubstitute: Architecture/, Domain/, Application/, Infrastructure/, Api/, ClientAdapters/ (new)
    └── RoomToRentRadarUIAppiumTests/ NUnit + Appium: Journeys/ (one file per story journey)
```

## 4. Dependency rule

```mermaid
flowchart BT
  Domain
  Ports --> Domain
  Application --> Ports
  Application --> Domain
  Sqlite[Datastore.Sqlite] --> Ports
  Infra[Infrastructure] --> Ports
  Api --> Application
  Api --> Infra
  Api --> Sqlite
  ClientAdapters[Client.Adapters] --> Ports
  Maui[RoomToRentRadar MAUI] --> ClientAdapters
  Maui --> Ports
```

- Core never references frameworks (MAUI, ASP.NET Core, HTTP, IdentityModel, SQLite, Cosmos) — enforced by `ArchitectureTests`.
- `RoomToRentRadar` (MAUI) **must not** reference `Application`, `Infrastructure`, `Datastore.*` (⚠ currently it does — fix per ADR-003).
- `Client.Adapters` references `Ports` **only for `Contracts`** (DTOs); it must not use `Inbound`/`Outbound` server ports or `Domain` types. Note: `Ports.csproj` references `Domain`, so these assemblies are still *available* to the client at compile time — the rule is enforced by an architecture test on namespaces used inside `Client.Adapters` and the MAUI project (`RoomToRentRadar.Ports.Inbound*`, `RoomToRentRadar.Ports.Outbound*`, `RoomToRentRadar.Domain*` forbidden).

## 5. Mobile client architecture

### 5.1 Pattern: MVVM + gateways
```
XAML Page ──binding──▶ PageModel ──▶ I<Feature>Gateway ──▶ Cached decorator ──▶ Http gateway ──▶ API
   (x:DataType)        ([ObservableProperty],             (ADR-004)            (ADR-003)
                        [RelayCommand], state machine)
```
- **PageModel state** is explicit: `Loading`, `Content`, `Empty`, `Error`, `Offline` (+ `IsRefreshing`). Every page renders all states (ui-ux-spec §4).
- PageModels receive navigation parameters via `IQueryAttributable`; no static state.
- Long lists: `CollectionView` with `RemainingItemsThreshold` for infinite scroll, fixed-height `DataTemplate`, compiled bindings.

### 5.2 Navigation (Shell)
Bottom `TabBar` (role-aware — ui-ux-spec §2): `explore`, `map`, `saved`, `messages`, `account`; landlord adds `my-listings`; admin adds `moderation`. Detail routes registered in `AppShell.xaml.cs`: `room` (`?id=`), `gallery`, `panorama`, `compare`, `filters`, `conversation` (`?id=`), `listing-editor` (`?id=`), `house-rules-editor`, `notifications`, `sign-in`, `register`, `moderation-room`, `moderation-report`.

### 5.3 DI registration (`MauiProgram.cs`, target)
```csharp
builder.Services.AddClientAdapters(apiOptions);          // gateways, cache, auth handler, SignalR
builder.Services.AddSingleton<ISessionStore, MauiSecureSessionStore>();
builder.Services.AddSingleton<IConnectivity, MauiConnectivity>();
builder.Services.AddTransientWithShellRoute<RoomDetailPage, RoomDetailPageModel>("room");
// ... one line per page
```

### 5.4 Device features
| Feature | API | Used by |
|---|---|---|
| Secure token storage | `SecureStorage` | ADR-005 |
| Preferences (guest campus, app language, seen house rules) | `Preferences` | BR-CMP-02, BR-I18N-02 |
| Connectivity | `Connectivity.ConnectivityChanged` | ADR-004 |
| Location (while in use) | `Permissions.LocationWhenInUse`, `Geolocation` | UC-06, UC-18, BR-LOC-01..02 |
| Dialer / Zalo | `PhoneDialer`, `Launcher.OpenAsync("https://zalo.me/…")` | UC-16 |
| Share image | SkiaSharp offscreen PNG rendering (`SkiaComparisonImageRenderer`) + `Share.RequestAsync(ShareFileRequest)` | US10 AC3 |
| Photo picking | `MediaPicker` (multi-select where supported) | US08 |
| SSO | `WebAuthenticator` | US13 |
| Push | FCM plugin (ADR-010) | US07, US14 |

## 6. Server architecture

### 6.1 Request pipeline (order matters)
```
ResponseCompression → ForwardedHeaders → ProblemDetailsMiddleware (exception → problem+json + errorCode)
→ RateLimiter → Authentication (JWT) → Authorization → AuditLoggingMiddleware (mutations)
→ StaticFiles(/media, immutable cache) → Controllers / ChatHub (/hubs/chat) → /api/health
```

### 6.2 Request flow (example `GET /api/rooms`)
```
RoomsController.Search(query) → ISearchRoomsUseCase.ExecuteAsync(RoomSearchRequest)
  → validate (BR-SRCH-02) → ICampusRepository.GetAsync(campusId)
  → IRoomSearchReadModel.QueryCandidatesAsync(bbox, filters)   // SQL bbox + indexed filters
  → HaversineDistanceCalculator / PolygonContainment (Domain)   // exact filter + distance
  → sort (BR-SRCH-04) → page (BR-SRCH-05) → map RoomCardDto → PagedResult<RoomCardDto>
```

### 6.3 Port catalogue (Outbound, server)
| Port | Adapter(s) | Notes |
|---|---|---|
| `IUserRepository`, `IAuditLogRepository` | `Sqlite*`, `InMemory*` (tests) | exist |
| `ICampusRepository` | `SqliteCampusRepository` | read-only reference data |
| `IAddressCatalogRepository` | `SqliteAddressCatalogRepository` | read-only address catalog (BR-ADDR-01..03) |
| `IRoomRepository` (write: Get/Add/Update by id+owner) | `SqliteRoomRepository` | aggregate persistence incl. amenities/safety/house rules |
| `IRoomSearchReadModel` (read: candidates, pins, similar, compare) | `SqliteRoomSearchReadModel` | read/write segregation (ISP) |
| `IRoomPhotoRepository`, `IPhotoStoragePort`, `IImageProcessorPort` | Sqlite / LocalDisk / Skia | ADR-008 |
| `IFavouriteRepository`, `ISavedSearchRepository`, `IAlertLogRepository` | Sqlite | |
| `IListingReportRepository` | Sqlite | |
| `ITravelTimeCacheRepository`, `ITravelTimePort` | Sqlite / ORS, Mock | ADR-007 |
| `IDirectionsPort` | `OpenRouteServiceDirectionsAdapter`, `MockDirectionsAdapter` | ADR-007 (in-app directions via `IGetRoomDirectionsUseCase`, no cache) |
| `IConversationRepository`, `IMessageRepository`, `IRealtimeNotifierPort` | Sqlite / SignalR (Api) | ADR-009 |
| `IDeviceRegistrationRepository`, `INotificationRepository`, `IPushNotificationPort` | Sqlite / FCM, Mock | ADR-010 |
| `IDomainEventPublisher` | `ChannelDomainEventPublisher` | in-process events (ListingPublished) |
| `IClock` | `SystemClock` | testable time (replace `DateTime.UtcNow` in new code) |
| `IPasswordHasherPort`, `IJwtTokenServicePort`, `IGoogleIdTokenVerifierPort`, `ISecurityAuditLoggerPort` | exist | ADR-005 |
| `IPaymentOrderRepository`, `IPaymentWebhookEventRepository` | `SqlitePaymentOrderRepository`, `SqlitePaymentWebhookEventRepository` | US15, ADR-016; BR-PAY-04/09/10/15 |
| `IPaymentProviderPort` | `SepayPaymentGatewayAdapter`, `MockPaymentProviderAdapter` (Development/CI only) | US15, ADR-016; BR-PAY-05/08/12/13; mock off by default, fail-fast outside Development |

### 6.4 Background jobs (`BackgroundService`)
| Job | Schedule | Work |
|---|---|---|
| `AlertMatcherService` | event-driven + every 5 min | BR-ALR-02..06 |
| `PhotoCleanupService` | hourly | delete unattached photos > 24 h (BR-MED-03) |
| `MediaReconciliationService` | hourly (`Media:Reconciliation:IntervalMinutes`, default 60; gate `Media:Reconciliation:Enabled`) | reconcile disk ↔ DB: delete unreferenced `rooms/...` files older than a 1 h grace period and log referenced keys with missing files (BR-MED-03, ADR-008); no startup sweep; a failed tick retries next interval |
| `HousekeepingService` | daily 03:00 ICT | prune notifications > 90 d, expired refresh tokens, travel-time cache > 30 d |
| `PaymentReconciliationService` | initial sweep immediately after startup, then every 60 s (`PeriodicTimer` + `TimeProvider`; fresh DI scope per tick; one sweep at a time; a failed tick logs the exception type and retries next tick) | recover `CAPTURED` payments missed while the Dev Tunnel was down (matched attempt `Succeeded`, other non-terminal attempts `Expired`), expire stale active orders with +5 min grace on provider 5xx/timeout (marking non-terminal attempts `Expired` when provider healthy), record unknown-order evidence as `UnmatchedOrder` without order mutation, never mark `Failed` from timeout alone (BR-PAY-12, BR-PAY-13, ADR-016); see §7.7 |

## 7. Cross-cutting concerns

### 7.1 Security
- AuthN/AuthZ per [ADR-005](adr/adr-005-authentication-and-session.md); policies on every controller action; ownership enforced **in use cases/repositories** by passing `currentUserId` (never trusting route ids alone).
- Student payment endpoints use future `PaymentPayerPolicy` (authenticated JWT, role-agnostic; equivalent to `RequireAuthenticatedUser`) plus use-case payer eligibility: active `Student`/`Admin` allowed, `Landlord` → `403 PAYMENT_NOT_ALLOWED`, locked account → `403 ACCOUNT_LOCKED`, anonymous → `401 UNAUTHORIZED`; role-filtering `StudentPolicy` is not used because it would reject a `Landlord` in middleware as `403 FORBIDDEN` before the use case could return `PAYMENT_NOT_ALLOWED` (ADR-016, BR-PAY-01).
- Rate limits (built-in `RateLimiter`): auth 10/min/IP, directions 10/min/user (`BR-DIR-03`), reports 10/day/user, chat 30/min/user, uploads 30/10 min/user, default 120/min/user.
- Uploads: magic-byte validation, size limit (Kestrel `MaxRequestBodySize` 11 MB on upload endpoint), EXIF stripping, random storage names.
- HTTPS + HSTS outside Development; CORS not needed (no browser client).
- PII: phone only to signed-in users (BR-AUTH-07); logs never contain tokens/passwords.

### 7.2 Error model
`application/problem+json` with `errorCode` — [ADR-012](adr/adr-012-api-contract-and-error-model.md). Every error response uses this shape. `ProblemDetailsMiddleware` catches all exceptions and maps them through one table (`ExceptionProblemMap`, rows below, first matching row wins). Framework-generated errors are covered by `ApiBehaviorOptions.InvalidModelStateResponseFactory` (model-binding 400 → `VALIDATION_FAILED` + `errors`, keys in camelCase) and `UseStatusCodePages` (bare 401/403/404/413/415 → `UNAUTHORIZED` / `FORBIDDEN` / `NOT_FOUND` / `FILE_TOO_LARGE` / `UNSUPPORTED_MEDIA_TYPE`; the `WWW-Authenticate` header is kept). Other bare status codes such as 405 are not covered. The rate limiter's `OnRejected` (429 → `RATE_LIMITED`) is added by its own task. Unhandled exceptions return 500 `INTERNAL_ERROR` with a fixed `detail`: no stack trace and no exception message is ever sent (the stack goes to the log only). Domain exceptions → HTTP:

| Exception | Status | errorCode (examples) |
|---|---|---|
| `DomainValidationException` with `ErrorCode` `DUPLICATE_ROOM` | 409 | `DUPLICATE_ROOM` |
| `DomainValidationException` (other) | 400 | `VALIDATION_FAILED`, or its own code: `INVALID_SORT_OPTION`, `INVALID_PRICE_RANGE`, `INVALID_AREA_RANGE`, `INVALID_DISTANCE_RANGE`, `CAMPUS_NOT_FOUND` |
| `InvalidCredentialsException`, `InvalidTokenException` | 401 | `INVALID_CREDENTIALS`, `INVALID_TOKEN` |
| `AccountLockedException` | 403 | `ACCOUNT_LOCKED` |
| `ForbiddenRoleException`, `LandlordNotApprovedException` | 403 | `FORBIDDEN_ROLE`, `LANDLORD_NOT_APPROVED` |
| `UserNotFoundException` | 404 | `NOT_FOUND` (generic on purpose, anti-IDOR) |
| `EntityNotFoundException` | 404 | its own code, e.g. `ROOM_NOT_FOUND` |
| `DuplicateEmailException`, `ConcurrencyConflictException`, `InvalidStateTransitionException`, `LimitExceededException` | 409 | `EMAIL_TAKEN`, `CONCURRENCY_CONFLICT`, `INVALID_STATE_TRANSITION`, `LIMIT_EXCEEDED`; the last two accept their own code, e.g. `LISTING_NOT_AVAILABLE`, `ALREADY_REPORTED` |
| any other exception | 500 | `INTERNAL_ERROR` |
| bare 401 / 403 / 404 / 413 / 415 (status code pages) | 401 / 403 / 404 / 413 / 415 | `UNAUTHORIZED`, `FORBIDDEN`, `NOT_FOUND`, `FILE_TOO_LARGE`, `UNSUPPORTED_MEDIA_TYPE` |
| precondition failures | 412 / 428 | `ETAG_MISMATCH`, `IF_MATCH_REQUIRED` |
| `FileTooLargeException` (> 10 MB, BR-MED-02) | 413 | `FILE_TOO_LARGE` |
| `UnsupportedMediaTypeException` (not JPEG/PNG by magic bytes) | 415 | `UNSUPPORTED_MEDIA_TYPE` |
| `PaymentNotAllowedException` (Chặng B) | 403 | `PAYMENT_NOT_ALLOWED` |
| `DomainValidationException` with `ErrorCode` `PAYMENT_INVALID_PURPOSE` (Chặng B) | 400 | `PAYMENT_INVALID_PURPOSE` |
| `PaymentConflictException` (Chặng B; or `InvalidStateTransitionException` accepting its own code) | 409 | own code: `ROOM_NOT_DEPOSITABLE`, `ROOM_DEPOSIT_IN_PROGRESS`, `ACTIVE_PAYMENT_ORDER_EXISTS`, `PAYMENT_IDEMPOTENCY_CONFLICT`, `PAYMENT_ATTEMPT_LIMIT_REACHED`, `PAYMENT_INVALID_STATE` |
| `PaymentLaunchTokenInvalidException` (Chặng B) | 404 | `PAYMENT_LAUNCH_TOKEN_INVALID` |
| `PaymentProviderUnavailableException` (Chặng B) | 503 | `PAYMENT_PROVIDER_UNAVAILABLE` |
| rate limiter | 429 | `RATE_LIMITED` |

The rate limiter row (429) is added by its own task; until then no code path produces it. Structurally invalid or truncated JPEG/PNG (beyond bad magic bytes) is also `415 UNSUPPORTED_MEDIA_TYPE`, and a pixel-cap violation (BR-MED-02) is `400 VALIDATION_FAILED`; upload rate limiting/429 remains unimplemented (follow-up).

### 7.3 Concurrency & idempotency
`Version` columns + `If-Match` ([ADR-012](adr/adr-012-api-contract-and-error-model.md)); idempotent PUT/DELETE for favourites and devices; `clientMessageId` for chat; `(SavedSearchId, RoomId)` for alerts. Payment creation uses `Idempotency-Key` + request fingerprint; webhook dedupe uses accepted `(Provider, ProviderEventKey)`; verified `Succeeded` + room `Available→Rented` + notifications commit in one atomic `BEGIN IMMEDIATE` SQLite transaction (ADR-016, BR-PAY-04/09/10).

### 7.4 Observability
`ILogger` structured logs (console); audit trail in `AuditLogs` (existing middleware + security logger); `/api/health` for liveness.

### 7.5 Configuration
| Key | Purpose | Default (root `appsettings.json`) |
|---|---|---|
| `Jwt:*` | issuer, audience, lifetimes, `SigningKey` (secret) | no key → fail fast outside Dev |
| `Sqlite:ConnectionString` | DB path | `Data Source=roomtorentradar.db` |
| `Sqlite:SeedDemoRooms`, `Sqlite:SeedExtendedDemoData` | demo room & child-table seeding (H4) | `false` in Production (`true` in Dev) |
| `Media:RootPath`, `Media:PublicBaseUrl` | photo storage | `media/` |
| `Media:Reconciliation:Enabled` | hourly disk ↔ DB orphan-media reconciliation job (BR-MED-03, ADR-008); `false` stops the job without changing the API contract | `true` |
| `Media:Reconciliation:IntervalMinutes` | reconciliation cadence in minutes; a missing, non-numeric, non-positive or out-of-range (above the `PeriodicTimer` maximum) value falls back to 60 | `60` |
| `Routing:OpenRouteServiceApiKey`, `Routing:UseMock` | ADR-007 | `UseMock=false` |
| `Push:FirebaseCredentialsPath`, `Push:UseMock` | ADR-010 | `UseMock=false` |
| `Payments:UseMockProvider`, `Payments:MerchantId`, `Payments:CheckoutSecretKey`, `Payments:IpnSecretKey`, `Payments:CheckoutInitUrl`, `Payments:OrderApiBaseUrl`, `Payments:PublicBaseUrl` | US15 SePay Payment Gateway Sandbox provider vs Development/CI mock (ADR-016, BR-PAY-08); secrets only in user-secrets/env; fail-fast outside Development when required keys are missing | `UseMockProvider=false`; sandbox URLs per ADR-016 §8; secrets/`PublicBaseUrl` unset |
| `GoogleAuth:*`, `GoogleAuth:UseMockVerifier`, `GoogleAuth:AllowedClientIds` | ADR-005 | `false` / `[]` |
| `Admin:SeedAccounts` | seeded admin accounts `[{Id?, Email, FullName, Password}]` | empty |
| `DemoData:Accounts` | dev-only demo accounts `[{Id, Email, FullName, Role, IsVerified, PhoneNumber?, StudentCode?, Password}]` (ignored outside Dev) | empty |
| `DemoData:SeedPhotos` | dev-only: attach the photos in `RoomToRentRadar.Api/SeedMedia/` to demo rooms and serve them under `/media/seed/rooms/` (ignored outside Dev) | `false` (`true` in `appsettings.Development.json`) |
| Client `ApiOptions:BaseUrl` | per build/environment | emulator `http://10.0.2.2:5000` |

### 7.6 Localization (NFR-08)
- **Client:** `Resources/Strings/AppResources.resx` (en-US, neutral/fallback) + `AppResources.vi.resx`. A singleton `LocalizedStrings` (indexer `this[string key]`, implements `INotifyPropertyChanged`) wraps `AppResources.ResourceManager`; XAML binds `{Binding [Key], Source={x:Static loc:LocalizedStrings.Instance}}`. `ILanguageService.SetLanguage(code)` sets `CultureInfo.CurrentUICulture`/`CurrentCulture` (+ `DefaultThread*`), saves `AppLanguage` in `Preferences`, raises `PropertyChanged(string.Empty)` so open pages re-render, and (signed in) calls the profile gateway (`updateMyProfile`). PageModels format money/dates with the current culture via shared converters — never `ToString("N0")` with a fixed culture.
- **Server:** only text the server itself generates is localized — push and inbox notifications. Templates per language live in the Application layer (`Resources/NotificationTexts.resx` + `.vi.resx`, plain .NET, no ASP.NET dependency) and are chosen from `Users.PreferredLanguage` (BR-I18N-04). API errors stay English `ProblemDetails` + `errorCode`; the client translates `errorCode`.
- **Reference data:** enums and catalog codes (room types, amenities, safety features, statuses) are sent as codes; the client maps code → label from `.resx`. Campus names are proper nouns and are not translated.

### 7.7 Sandbox payment setup (US15)

SePay **Payment Gateway Sandbox** is the real payment provider; `MockPaymentProviderAdapter` exists only for Development/CI (ADR-016, BR-PAY-08). Production money movement and production provider credentials are out of course scope.

**Provider selection (DI + `PaymentSettings.ValidateForEnvironment`):**

| Environment / configuration | Startup | `IPaymentProviderPort` |
|---|---|---|
| Development, `Payments:UseMockProvider=true` | OK; no merchant keys, network call or URL check required (mock webhook auth still compares `X-Secret-Key` with `Payments:IpnSecretKey`, so an unset key rejects all IPNs) | `MockPaymentProviderAdapter` with shared `MockPaymentScenarioStore` |
| Development, `UseMockProvider=false`, all 6 required keys present | OK only when `CheckoutInitUrl`/`OrderApiBaseUrl` are absolute HTTPS URLs on the approved sandbox hosts (`pay-sandbox.sepay.vn` / `pgapi-sandbox.sepay.vn`, no userinfo, default port) and `PublicBaseUrl` is absolute HTTPS | `SepayPaymentGatewayAdapter` |
| Development, `UseMockProvider=false`, any required key missing | Warning only; never falls back to mock | `UnconfiguredPaymentProviderAdapter` — fail-closed: checkout form and lookup throw `PaymentProviderUnavailableException` (`503 PAYMENT_PROVIDER_UNAVAILABLE`), webhook auth is always `Rejected` |
| Non-Development, `UseMockProvider=true` | Startup fails (`InvalidOperationException`: mock payment provider prohibited outside Development) | — |
| Non-Development, `UseMockProvider=false`, any required key missing | Startup fails, naming only the missing keys (no secret values) | — |
| Non-Development, `UseMockProvider=false`, all keys present | OK only with the same approved sandbox hosts (`pay-sandbox.sepay.vn` / `pgapi-sandbox.sepay.vn`) and HTTPS `PublicBaseUrl` | `SepayPaymentGatewayAdapter` |

`Payments:RateLimitPerMinute` and `Payments:WebhookRateLimitPerMinute` (both default 60) must be positive or startup fails.

**Local configuration:**

Copy `RoomToRentRadar.Api/appsettings.Development.local.json.example` to `RoomToRentRadar.Api/appsettings.Development.local.json` (git-ignored via `appsettings.*.local.json`) and replace the placeholders, or provide the same keys via `dotnet user-secrets` / environment variables (e.g. `Payments__MerchantId`). The API loads `appsettings.{Environment}.local.json` when present. Never commit real sandbox credentials.

`Payments:UseMockProvider` (default `false`) selects the Development/CI mock; the 6 required keys for SePay are:

| Required key | Purpose |
|---|---|
| `Payments:MerchantId` | SePay sandbox merchant identifier (checkout form `merchant` field and Basic Auth username for order lookup) |
| `Payments:CheckoutSecretKey` | Signs the browser-submitted checkout form (HMAC-SHA256) and is the Basic Auth password (`MerchantId:CheckoutSecretKey`) for order lookup; never sent to the client or browser |
| `Payments:IpnSecretKey` | Separate secret compared with the webhook `X-Secret-Key` header using constant-time `CryptographicOperations.FixedTimeEquals` before any JSON parsing; distinct from the checkout key |
| `Payments:CheckoutInitUrl` | Browser auto-submit action for the signed form: `https://pay-sandbox.sepay.vn/v1/checkout/init` (its origin is also the launcher CSP `form-action`) |
| `Payments:OrderApiBaseUrl` | Order-detail lookup base: `https://pgapi-sandbox.sepay.vn` → `GET {OrderApiBaseUrl}/v1/order/detail/{order_invoice_number}` for cancel and reconciliation |
| `Payments:PublicBaseUrl` | Public HTTPS API origin (Dev Tunnel, ADR-013) used to build the checkout return URL (`/api/payments/return?orderId=...`); `http://localhost:5000` is not a valid provider callback URL |

No raw IPN body, HTTP headers, card data or PII is logged or stored: the IPN parser hashes the raw body for `PayloadSha256`, discards non-whitelisted wire fields (`card_number`, `card_holder_name`, …) and keeps only whitelisted normalized fields; rejected-auth events store the hash only.

**SePay Payment Gateway Sandbox setup:**

1. Use **SePay Payment Gateway Sandbox** (hosted gateway merchant), not SePay Bank Webhook Test Mode — the two differ in endpoint, payload, credentials and authentication (ADR-016).
2. Take the sandbox `MerchantId` and checkout secret from the shared team sandbox account and store them only in user-secrets/env or the git-ignored local config file.
3. In Payment Gateway → IPN settings, choose authentication type `SECRET_KEY`, set a separate IPN secret key (`Payments:IpnSecretKey`) and set the IPN URL to `https://<public-dev-tunnel-host>/api/webhooks/payments/sepay`.
4. Expose the API over Microsoft Dev Tunnels HTTPS per ADR-013 (public HTTPS origin forwarding to `http://localhost:5000`); set `Payments:PublicBaseUrl` to that HTTPS origin and keep it, and the IPN URL configured in SePay, in sync whenever the tunnel URL changes.
5. Outbound HTTPS (443) to `pay-sandbox.sepay.vn` and `pgapi-sandbox.sepay.vn` is required. The browser auto-posts the HMAC-SHA256 signed form to `https://pay-sandbox.sepay.vn/v1/checkout/init`; order lookup calls `GET https://pgapi-sandbox.sepay.vn/v1/order/detail/{order_invoice_number}` with Basic Auth where `order_invoice_number` = `ProviderOrderRef` (`RTR-{OrderId12}-A{n}`).

**Switching between mock and SePay:**

- `PaymentOrders.Provider` is snapshotted at order creation (`Mock` or `SepayGateway`); changing `Payments:UseMockProvider` never rewrites existing orders.
- Mock and SePay orders share the same SQLite database. The reconciliation worker only queries active (`Created`/`Pending`) orders whose snapshotted `Provider` matches the configured provider (`ListActiveAsync(..., provider)`); active orders of another provider are left untouched (no lookup/expiry). Prefer not to switch providers while active orders of the other provider exist.
- Before switching: finish, cancel, expire or reconcile active orders until none remain, or isolate/reset the local Development database (for example remove the git-ignored `roomtorentradar.db` with its `-wal`/`-shm` files). Then change `Payments:*` and restart the API so `PaymentSettings` and `IPaymentProviderPort` are rebuilt.
- Run a single API process (local-disk SQLite + in-process worker, ADR-013); no runtime guard prevents mixing providers; automatic provider scoping only prevents the worker from reconciling the wrong provider's active orders.

**Known limitations:**

- The reconciliation worker queries only active orders (`Created`/`Pending`) for the configured provider in batches of up to 100 per sweep (`ListActiveAsync`). Each batch advances a keyset cursor over `(ExpiresAtUtc, Id)` across sweeps and restarts from the beginning after the last batch; the use case returns the processed count and has-more flag from the same query, and the worker logs a warning when more active orders remain. Worker/use-case structured logs carry `paymentOrderId`, `correlationId`, `providerEventKey` (when an event exists), outcome/review reason and exception type, without secrets, raw payload or PII. A late IPN for an order already in a terminal state is handled by the webhook path → `RequiresReview`, not by the worker.
- The 60 s tick is scheduling granularity, not an exact timer; the hold TTL remains 15 minutes, with up to +5 minutes provider-outage grace on lookup 5xx/timeout.
- Single API instance assumption (one process owns the SQLite file and the background worker; ADR-013).
- Real SePay Sandbox smoke checks (signed form accepted, lookup by invoice ref, real IPN) are manual; the real IPN-from-internet check (`I03`) waits for a Dev Tunnel.

## 8. Performance budget & tactics

| Target | Tactic |
|---|---|
| List ≤ 3 s (NFR-01) | cache-then-network; `RoomCardDto` ~0.5 KB × 20; thumbs ≤ 60 KB; compiled bindings; server read cache 30 s of **caller-independent** card data only — `isFavourite` and other per-user fields are merged per request, never cached across users |
| Filter ≤ 2 s (NFR-02) | 300 ms debounce; count-only query for live count in filter sheet; indexed bbox query + in-memory exact filter |
| Map ≤ 2 s | `RoomCardDto` (~0.5 KB, includes lat/lng) max 200 ≈ 100 KB compressed-friendly; pin preview needs no extra request |
| Detail instant feel | navigate with card data → render header immediately → fetch detail with `If-None-Match` |
| Alerts ≤ 15 min | event-driven matcher + 5-min sweep |
| Chat ≤ 2 s | SignalR WebSockets; optimistic bubbles |

## 9. Testing strategy

| Layer | Tooling | What |
|---|---|---|
| Domain | NUnit | invariants, state machine (all transitions), geometry, safety score, criteria matching, structural JPEG/PNG validation & pixel caps |
| Application | NUnit + NSubstitute (ports) | each use case: happy path + every `E*` flow in use-cases.md + ownership |
| Datastore | NUnit + SQLite `:memory:` | repository contracts, concurrency (`Version`), migrations |
| Infrastructure | NUnit | adapters with fake HTTP handlers (ORS, FCM); fail-closed image processor & metadata policy, media inventory/reconciliation |
| Api | NUnit + `WebApplicationFactory` | status codes, `errorCode`, policies, rate limits, background job gating/scheduling |
| Client.Adapters | NUnit + fake `HttpMessageHandler` | token refresh single-flight, cache decorators, offline queue |
| E2E | Appium | one journey per story (`Journeys/US01_BrowseListingsJourney.cs` …) |
| Architecture | reflection tests | dependency rule, aggregates have `ConcurrencyToken`, MAUI references |

## 10. Migration from current state (develop2 @ 8524ad8)

1. Replace MAUI template (`Data/`, `Models/`, template Pages/PageModels, `GlobalUsings` entries) with the shell in §5.2.
2. ~~Create `RoomToRentRadar.Client.Adapters`~~ (done in PR #22 with the Auth gateway); remaining: `AuthTokenHandler`, cache store, other gateways, and the architecture test on MAUI references.
3. Add `*.db` to `.gitignore`, untrack `RoomToRentRadar.Api/roomtorentradar.db`.
4. Introduce migration runner + `Users.SelectedCampusId`, `Users.Version`.
5. ~~Generalise `AuthExceptionHandlingMiddleware` → `ProblemDetailsMiddleware` with `errorCode`.~~ (done in T00.5)
6. **PR #16 (US04) is the foundation for `Room`** (team decision 2026-11-11): it is aligned to [erd.md](erd.md) §4.4 and merged first; PR #6 (US02) and PR #13 (US03) then rebase onto it and keep only their own use cases/endpoints.
7. ~~Update `AGENTS.md` project map~~ (done — moved to repo root, 2026-11-11). Still to do: GUARDRAILS wording (Datastore split, client gateways, SQLite only).
