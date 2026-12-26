# ADR-016: Online room deposit payment architecture, lifecycle and SePay Gateway integration (extends ADR-011)

- **Status:** Accepted
- **Date:** 2026-12-15 (accepted 2026-12-23)
- **Deciders:** Group 2 (synced with Google Sheet `US15` = Online room deposit payment)
- **Related:** US15 / T15.1, BR-PAY-01..15, UC-53..UC-57, ADR-001, ADR-002, ADR-003, ADR-004, ADR-005, ADR-010, ADR-011 (extends), ADR-012, ADR-013, [erd.md](../erd.md), [docs/api/openapi.yaml](../api/openapi.yaml) (payment contract promoted from the proposed contract in T15.2), [business-analysis.md](../business-analysis.md) (§7.16)

## Context

Students need to pay a room deposit online so that a verified room is reserved for them while the landlord is notified. The MVP currently has listings with a declared deposit (`Rooms.DepositVnd`) but no collection flow. US15 adds online room deposit payment without turning the project into a wallet, escrow, or payout system.

Three concepts are deliberately separate:

| Concept | Meaning | Source of truth | Notes |
|---|---|---|---|
| `Rooms.DepositVnd` | Listing price declared by the landlord | `Rooms` row | Not proof that money was collected; can be `0` (then the room is not depositable). |
| `PaymentOrder` | Collection request created by the server for one payer and one purpose | `PaymentOrders` aggregate | Snapshots `AmountVnd = Rooms.DepositVnd` and `Currency = VND`; owns the 15-minute exclusive room hold. |
| `PaymentAttempt` | One checkout/try through the payment provider | `PaymentAttempts` entity owned by `PaymentOrder` | One `ProviderOrderRef` per attempt; max 3 attempts within the 15-minute window. |

Scope boundaries for US15 / T15.1:

- `PurposeType` is `RoomDeposit` only in this release. The 5 student payment endpoints use future `PaymentPayerPolicy` (authenticated JWT, role-agnostic — equivalent to `RequireAuthenticatedUser`), not role-filtering `StudentPolicy` (which would reject a `Landlord` in middleware as `403 FORBIDDEN` before the use case could return `PAYMENT_NOT_ALLOWED`), followed by use-case payer eligibility: active `Student` or `Admin` allowed; `Landlord` → `403 PAYMENT_NOT_ALLOWED`; anonymous → `401 UNAUTHORIZED`; locked account → `403 ACCOUNT_LOCKED`. The server derives `AmountVnd` from `Rooms.DepositVnd` for an `Available` room whose owner is a verified, non-locked landlord; the client never supplies amount, currency, status, or payer.
- Creating a valid order holds the room exclusively for 15 minutes (`ExpiresAtUtc = CreatedAtUtc + 15 min`). Active statuses are `Created` and `Pending`. At most one active order exists per `RoomId` and at most one active order per `PayerUserId`. The raw short-lived launch URL (`checkoutAction`) is returned only once in the direct responses that mint a new raw token — `201 createPaymentOrder` (attempt #1) and `200 createPaymentAttempt` (new attempt) — and is never persisted or re-served: only `LaunchTokenHash` (SHA-256) is stored, so `200` idempotent replay, `getMyPaymentOrder`, and `cancelPaymentOrder` always return `checkoutAction: null`; a client needing a new launcher calls `createPaymentAttempt` while the order is active/unexpired and `AttemptCount < 3`, and the old raw token cannot be reissued.
- A verified provider result (`POST /api/webhooks/payments/sepay` or `PaymentReconciliationService`) for an active order (`Created` or `Pending`) matches any attempt's `ProviderOrderRef` and amount/currency/transaction reference, moves `PaymentOrder` to `Succeeded`, marks the matched `PaymentAttempt` `Succeeded` (from `Initiated`/`Launched`) and other non-terminal attempts `Expired`, and atomically moves the room from `Available` to `Rented` (`ADR-016` extends `ADR-011`; `ADR-011` stays unchanged) and creates notifications/pushes. For a correlated known order, if the room is no longer `Available`, or evidence is late, mismatched, voided, or contradictory/conflicting, the order goes to `RequiresReview` instead; an IPN whose reference matches no order is recorded as `UnmatchedOrder` with no order mutation. `ConfirmSucceeded` requires matching amount/currency, `ReviewReasonCode != TransactionVoid`, room still `Available`, and no other active (`Created`/`Pending`) `PaymentOrder` for the same `RoomId`, checked inside the same `BEGIN IMMEDIATE` transaction; a `TransactionVoid` review can only be resolved via `ResolveOffline` even if the room later becomes `Available` through normal landlord/room moderation flow.
- A verified terminal provider failure for a matched attempt marks only that attempt `Failed`; the order stays active (`Created`/`Pending`) while `AttemptCount < 3` and before `ExpiresAtUtc`, the hold continues, and the student may retry via `createPaymentAttempt`. The order itself becomes `Failed` only when the provider reports a verified terminal failure for the order itself or when the final allowed attempt (`AttemptNumber = 3`) fails and no attempts remain; then `FailedAtUtc` is set, the failed attempt is `Failed`, other non-terminal attempts (`Initiated`/`Launched`) are marked `Expired`, the hold is released, history is retained, and no further attempts are allowed. Timeouts never mark an attempt or the order `Failed`.
- Out of scope: wallet balance, escrow, automatic landlord payout, automated online refunds (`Refunds` table does not exist), and real-money production payments. Manual refunds happen outside the system after an Admin resolves an exception as `ResolvedOffline` with a mandatory note.
- Course-scope environment: SePay **Payment Gateway Sandbox** only, with a real adapter and a Development/CI-only mock; the public IPN endpoint is exposed through Microsoft Dev Tunnels HTTPS (ADR-013). Secrets live in user-secrets/environment variables, never in git or the MAUI client.

Business rules (full text in [business-analysis.md §7.16](../business-analysis.md); this ADR is their architecture reference):

| Rule | Title |
|---|---|
| BR-PAY-01 | Eligibility, payer & server-side price source |
| BR-PAY-02 | 15-minute exclusive room hold, max 1 active order per room |
| BR-PAY-03 | Max 1 active order per payer |
| BR-PAY-04 | Idempotent order creation (Idempotency-Key + request fingerprint; replay returns checkoutAction null) |
| BR-PAY-05 | Signed checkout launcher (launchToken hash-only, raw launchUrl returned once, HTML auto-POST, short TTL, no-store) |
| BR-PAY-06 | Server-authoritative status; return deep-link is UX signal only; no offline truth cache |
| BR-PAY-07 | Payment attempts: max 3 per order, attempt failure vs order Failed, one ProviderOrderRef per attempt, If-Match |
| BR-PAY-08 | Provider adapter, mock off by default, fail-fast config, provider outage != failure |
| BR-PAY-09 | IPN X-Secret-Key auth (FixedTimeEquals), append-only zero-PII event log, dedupe (nullable ProviderEventKey on rejected-auth rows) |
| BR-PAY-10 | Verified success -> atomic PaymentOrder Succeeded + Attempt Succeeded + Room Available->Rented + notifications/push |
| BR-PAY-11 | Mismatch/late/void/contradictory evidence (known order) -> RequiresReview; unknown order -> UnmatchedOrder, never silent success |
| BR-PAY-12 | Cancellation checks provider (not CAPTURED) and expiry/reconciliation policy (+5 min grace) |
| BR-PAY-13 | PaymentReconciliationService 60-second recovery/expiry job |
| BR-PAY-14 | Admin review resolution ConfirmSucceeded (excludes TransactionVoid evidence) vs ResolveOffline (5–500 note), If-Match + AuditLogs + notification |
| BR-PAY-15 | Least-privilege query surfaces (Student/Landlord/Admin), anti-IDOR 404, zero PII in receipts/webhook log, no hard delete (FK RESTRICT) |

### Why the OpenAPI contract was staged

`docs/api/openapi.yaml` is not a free-standing document: CI runs Contract Sync Tests that lock its `paths` and `components` 1:1 to compiled C# contracts (ADR-012 §1):

- `ProblemCodesOpenApiSyncTests` — `ProblemDetails.errorCode.examples` must equal `ProblemCodes.All` in both directions.
- `ContractEnumsOpenApiSyncTests` — checked C# enums, including `NotificationType` and `NotificationDto.targetType`, must match OpenAPI enum names and order 1..N.
- `ContractsOpenApiSyncTests` — every shared request/response `record` with an OpenAPI schema must match its properties 1:1.
- `GatewayOperationMapTests` — every operation must map to an `I*Gateway` method (or an approved non-client exclusion), `If-Match` operations must take `long expectedVersion`, and gateway interface/method counts are fixed.
- `HttpGatewayStubsTests` — gateway real/stub operationId coverage stays aligned with gateway interfaces; `CompareContractsAndMockTests` anchors `/api/rooms/compare` to `/api/rooms/{roomId}` so no path may be inserted between them.

T15.1 is documentation-only (zero C#/XAML/SQL/test changes). Adding payment paths, error codes, or enum values directly to `docs/api/openapi.yaml` now would turn CI red. The payment contract was therefore staged as a proposed file (a complete, self-contained OpenAPI 3.1.0 document) and promoted atomically into `docs/api/openapi.yaml` in T15.2 (Chặng B); the proposed file was deleted.

## Options considered

| Option | Pros | Cons | Verdict |
|---|---|---|---|
| Mock-only payment provider | No merchant account, no tunnel, deterministic tests | No real hosted checkout/IPN evidence; sandbox integration unproven | Rejected as the only provider — kept as a Development/CI adapter. |
| **SePay Payment Gateway Sandbox** | Hosted checkout form with browser auto-submitted HMAC-SHA256 signed form, independent IPN secret, order lookup API, free sandbox, fits course demo on laptop + Dev Tunnels | Requires sandbox credentials, public HTTPS IPN via Dev Tunnels, provider-specific signing/mapping | **Chosen** as the real adapter (`PaymentProvider = SepayGateway`). |
| SePay Bank Webhook Test Mode | Simulates a bank transaction webhook without a real bank | Different integration: no hosted merchant checkout, different payload and auth; not a gateway order | Not used; must not be mixed with Gateway Sandbox. |
| VNPay / another gateway | Alternative provider features | New onboarding, different signing/redirect/IPN model, not set up for the team; no advantage at this stage | Not selected; `IPaymentProviderPort` keeps the door open via a new adapter/ADR. |

### SePay Payment Gateway Sandbox vs SePay Bank Webhook Test Mode

These are two different SePay integrations. Credentials, payloads, statuses, and authentication from one must never be used to fake the other.

| Aspect | SePay Payment Gateway Sandbox (used) | SePay Bank Webhook Test Mode (not used) |
|---|---|---|
| Integration type | Hosted payment gateway with merchant orders and checkout | Fake bank-account transaction webhook for reconciliation demos |
| Checkout | Browser auto-submits the HMAC-SHA256 signed form to `POST https://pay-sandbox.sepay.vn/v1/checkout/init` | No hosted checkout or merchant order |
| Callback | IPN `POST /api/webhooks/payments/sepay`, authenticated by header `X-Secret-Key` (`IpnSecretKey`) | Bank webhook in Test Mode with its own auth/payload model |
| Reference | `order_invoice_number` = `ProviderOrderRef` (`RTR-{OrderId12}-A{attemptNumber}`) | Bank transaction reference, not a gateway invoice number |
| Order lookup | `GET https://pgapi-sandbox.sepay.vn/v1/order/detail/{order_invoice_number}` with Basic Auth | Not applicable to gateway orders |
| Secrets | `MerchantId`, `CheckoutSecretKey`, `IpnSecretKey` (IPN key distinct from checkout key) | Different Test Mode configuration |
| Decision | Real adapter + Development/CI mock | Explicitly excluded |

## Decision

### 1. Chosen provider and environment

We will use **SePay Payment Gateway Sandbox** through outbound port `IPaymentProviderPort`:

- `SepayPaymentGatewayAdapter` builds the HMAC-SHA256 signed checkout form that the browser auto-submits to `POST https://pay-sandbox.sepay.vn/v1/checkout/init` (creating an order or attempt makes no outbound provider call), authenticates IPNs against the raw body (`X-Secret-Key` compared in constant time before any parsing) and normalizes the snake_case wire payload into the internal camelCase `SepayIpnRequest` (§8), and performs order lookup (`GET https://pgapi-sandbox.sepay.vn/v1/order/detail/{order_invoice_number}`, Basic Auth) for cancel and reconciliation.
- `MockPaymentProviderAdapter` exists only for Development and CI. `Payments:UseMockProvider` defaults to `false`; enabling it outside Development fails fast at startup (GUARDRAILS §1.5.4). No other mock/fake may pretend to confirm a payment.
- Required configuration keys: `Payments:MerchantId`, `Payments:CheckoutSecretKey`, `Payments:IpnSecretKey`, `Payments:CheckoutInitUrl`, `Payments:OrderApiBaseUrl`, `Payments:PublicBaseUrl`. Startup fails fast outside Development when real-provider mode is active and any required key is missing.
- Secrets are stored only in user-secrets or environment variables on the API host, never in git and never in the MAUI app (ADR-003). Credentials come from the shared team SePay Payment Gateway Sandbox account documented in [business-analysis.md §10](../business-analysis.md) (user-secrets/env only); sandbox and production credentials are never shared.
- Demo IPN/return URLs point at the API exposed through Microsoft Dev Tunnels HTTPS (`Payments:PublicBaseUrl`, ADR-013); `http://localhost:5000` is not a valid provider callback URL.

### 2. Staged OpenAPI contract promotion

Two lifecycles are kept separate (Phương án A):

- **Runtime-synchronized contract:** `docs/api/openapi.yaml` keeps its `paths` and `components` 1:1 synchronized with C# code. T15.1 does not touch them, so all Contract Sync Tests stay green.
- **Frozen proposed payment contract (historical, promoted in T15.2):** the T15.1 proposed contract was a complete OpenAPI 3.1.0 document defining all 12 payment operations, security schemes, headers, DTO/enum schemas, and the `x-runtime-sync-delta` manifest. It was frozen after T15.1, then promoted into `docs/api/openapi.yaml` in T15.2 and the proposed file was deleted. For the SePay IPN endpoint it documented the raw provider wire body with the documentation-only snake_case `SepayIpnWirePayload` schema (never model-bound), separate from the internal normalized camelCase `SepayIpnRequest` produced only after raw-body authentication and parsing (BR-PAY-09, §8).

The `x-runtime-sync-delta` manifest recorded what Chặng B had to apply atomically when promoting the proposed contract into the runtime file:

| Delta item | Count | Content |
|---|---|---|
| New `ProblemCodes` | 10 | `ROOM_NOT_DEPOSITABLE`, `ROOM_DEPOSIT_IN_PROGRESS`, `ACTIVE_PAYMENT_ORDER_EXISTS`, `PAYMENT_IDEMPOTENCY_CONFLICT`, `PAYMENT_INVALID_PURPOSE`, `PAYMENT_NOT_ALLOWED`, `PAYMENT_INVALID_STATE`, `PAYMENT_ATTEMPT_LIMIT_REACHED`, `PAYMENT_PROVIDER_UNAVAILABLE`, `PAYMENT_LAUNCH_TOKEN_INVALID` |
| Appended `NotificationType` values | 4 | `DepositPaymentSucceeded`, `RoomDepositReceived`, `DepositPaymentRequiresReview`, `DepositReviewResolved` |
| Appended `NotificationTargetType` value | 1 | `PaymentOrder` |
| New Domain enums (Chặng A) | 5 | `PaymentOrderStatus` (8), `PaymentAttemptStatus` (5), `PaymentPurposeType` (1), `PaymentProvider` (2), `PaymentReviewResolutionAction` (2); fixed order 1..N, registered in `ContractEnumsOpenApiSyncTests` in Chặng B |
| Client gateways | 3 interfaces / 9 methods | `IPaymentGateway` (5), `ILandlordPaymentGateway` (1), `IAdminPaymentGateway` (3) |
| Non-client operationIds | 3 | `launchPaymentCheckout`, `handlePaymentReturn`, `receiveSepayPaymentNotification` |

Promotion gate in Chặng B (completed in T15.2): merge the proposed `paths` plus the complete proposed `components` set (`securitySchemes`, `headers`, `parameters`, `responses`, `schemas`) into `docs/api/openapi.yaml`, delete the proposed file, add the 10 codes to `ProblemCodes.All`, append the notification enum values, register the 5 payment Domain enums in `ContractEnumsOpenApiSyncTests`, implement the 3 ISP client gateways, and update the sync tests (`ProblemCodesOpenApiSyncTests`, `ContractEnumsOpenApiSyncTests`, `ContractsOpenApiSyncTests`, `GatewayOperationMapTests`, `HttpGatewayStubsTests`; `CompareContractsAndMockTests` anchor unchanged) — in one PR, only when Backend API + Domain/Ports + Client.Adapters are all implemented and green. Rollout stages (future code task IDs will be assigned by PO/SM in the project plan):

| Stage | Content | Runtime OpenAPI touched? |
|---|---|---|
| T15.1 (this ADR) | ADR-016, ERD, proposed OpenAPI, PRD/BA/UC/architecture docs | No (paths/components unchanged) |
| Chặng A | Core Domain/Ports/Enums/DTOs, SQLite migration/repositories, SePay + Mock adapters, use cases | No; must not touch `ProblemCodes.All`, `NotificationType`, `Client.Adapters`, or `docs/api/openapi.yaml` |
| Chặng B (completed in T15.2) | Controllers, webhook, `PaymentReconciliationService`, 3 ISP client gateways, atomic OpenAPI promotion, sync test updates | Yes, atomic promotion into `docs/api/openapi.yaml` + delete proposed file |
| Chặng C | MAUI payment/receipt/admin-review screens, i18n EN/VI strings, E2E journeys | No (consumes Chặng B gateways) |

### 3. Hexagonal architecture and 12 single-action use cases

```mermaid
flowchart TB
  MAUI["MAUI app (Pages and PageModels)"]
  GW1["IPaymentGateway"]
  GW2["ILandlordPaymentGateway"]
  GW3["IAdminPaymentGateway"]
  API["ASP.NET Core API controllers"]
  UC["Application use cases (12 single-action)"]
  DOM["Domain: PaymentOrder aggregate + PaymentAttempt"]
  DB[("SQLite: PaymentOrders, PaymentAttempts, PaymentWebhookEvents")]
  PORT["IPaymentProviderPort"]
  SEPAY["SepayPaymentGatewayAdapter"]
  MOCK["MockPaymentProviderAdapter (Development/CI only)"]
  EXT["SePay Payment Gateway Sandbox"]
  IPN["IPN: POST /api/webhooks/payments/sepay"]

  MAUI --> GW1
  MAUI --> GW2
  MAUI --> GW3
  GW1 --> API
  GW2 --> API
  GW3 --> API
  API --> UC
  UC --> DOM
  UC --> PORT
  UC --> DB
  PORT --> SEPAY
  PORT --> MOCK
  SEPAY --> EXT
  EXT -->|"IPN via Microsoft Dev Tunnels HTTPS"| IPN
  IPN --> API
```

Dependency direction follows ADR-001/ADR-003: Domain/Ports/Application are pure C#; MAUI depends only on the 3 client gateways (never on Application, Infrastructure, Datastore, or provider secrets); adapters depend on Ports; the API is the composition root. `PaymentOrder` is the aggregate root with `PaymentAttempt` as an owned entity and exposes `ConcurrencyToken` (`Version`). SQLite is reached only through `IPaymentOrderRepository` and `IPaymentWebhookEventRepository`; the provider is reached only through `IPaymentProviderPort`. No offline cache is ever the source of truth for payment state (ADR-004); every payment read is network-only.

Inbound use case ports (one `ExecuteAsync` each):

| Inbound port | Purpose / serving surface |
|---|---|
| `ICreatePaymentOrderUseCase` | `POST /api/me/payment-orders` (`createPaymentOrder`) |
| `IGetMyPaymentOrderUseCase` | `GET /api/me/payment-orders/{paymentOrderId}` (`getMyPaymentOrder`) |
| `IListMyPaymentOrdersUseCase` | `GET /api/me/payment-orders` (`listMyPaymentOrders`) |
| `ICreatePaymentAttemptUseCase` | `POST /api/me/payment-orders/{paymentOrderId}/attempts` (`createPaymentAttempt`) |
| `ICancelPaymentOrderUseCase` | `POST /api/me/payment-orders/{paymentOrderId}/cancel` (`cancelPaymentOrder`) |
| `IRenderPaymentCheckoutFormUseCase` | `GET /api/payments/checkout/{launchToken}` (`launchPaymentCheckout`) |
| `IProcessSepayWebhookUseCase` | `POST /api/webhooks/payments/sepay` (`receiveSepayPaymentNotification`) |
| `IReconcilePendingPaymentsUseCase` | Invoked by `PaymentReconciliationService` every 60 s (no HTTP route) |
| `IListLandlordDepositReceiptsUseCase` | `GET /api/landlord/payment-orders` (`listLandlordDepositReceipts`) |
| `IListAdminPaymentOrdersUseCase` | `GET /api/admin/payment-orders` (`listAdminPaymentOrders`) |
| `IGetAdminPaymentOrderUseCase` | `GET /api/admin/payment-orders/{paymentOrderId}` (`getAdminPaymentOrder`) |
| `IResolvePaymentOrderReviewUseCase` | `POST /api/admin/payment-orders/{paymentOrderId}/resolve-review` (`resolvePaymentOrderReview`) |

`GET /api/payments/return` (`handlePaymentReturn`) is a non-client server-rendered HTML page that only emits the deep-link UX signal; it performs no state mutation.

Outbound ports: `IPaymentProviderPort` (SePay adapter / mock adapter), `IPaymentOrderRepository`, `IPaymentWebhookEventRepository` (append-only). SQLite repositories implement the two repository ports.

Client gateways (ISP, ADR-003; future Chặng B, methods listed here for contract parity):

| Gateway | Methods |
|---|---|
| `IPaymentGateway` | `createPaymentOrder`, `listMyPaymentOrders`, `getMyPaymentOrder`, `createPaymentAttempt`, `cancelPaymentOrder` |
| `ILandlordPaymentGateway` | `listLandlordDepositReceipts` |
| `IAdminPaymentGateway` | `listAdminPaymentOrders`, `getAdminPaymentOrder`, `resolvePaymentOrderReview` |

Operation metadata for the proposed contract:

| # | Method and path | operationId | Gateway / scope | Auth and required headers |
|---:|---|---|---|---|
| 1 | `POST /api/me/payment-orders` | `createPaymentOrder` | `x-target-gateway: IPaymentGateway` | JWT (`PaymentPayerPolicy`, role-agnostic) + use-case payer eligibility (`Student`/`Admin` allowed; `Landlord` → `403 PAYMENT_NOT_ALLOWED`; locked → `403 ACCOUNT_LOCKED`); `Idempotency-Key`; `201` mints attempt #1 + raw `launchUrl` once (`checkoutAction`), `200` replay returns `checkoutAction: null` |
| 2 | `GET /api/me/payment-orders` | `listMyPaymentOrders` | `x-target-gateway: IPaymentGateway` | JWT (`PaymentPayerPolicy`, role-agnostic) + use-case payer eligibility; offset paging |
| 3 | `GET /api/me/payment-orders/{paymentOrderId}` | `getMyPaymentOrder` | `x-target-gateway: IPaymentGateway` | JWT (`PaymentPayerPolicy`, role-agnostic) + use-case payer eligibility; returns strong `ETag`; `checkoutAction` always `null` |
| 4 | `POST /api/me/payment-orders/{paymentOrderId}/attempts` | `createPaymentAttempt` | `x-target-gateway: IPaymentGateway` | JWT (`PaymentPayerPolicy`, role-agnostic) + use-case payer eligibility; strong `If-Match`; returns fresh `checkoutAction` (`launchUrl` shown once; only hash stored) |
| 5 | `POST /api/me/payment-orders/{paymentOrderId}/cancel` | `cancelPaymentOrder` | `x-target-gateway: IPaymentGateway` | JWT (`PaymentPayerPolicy`, role-agnostic) + use-case payer eligibility; strong `If-Match`; response `checkoutAction` always `null` |
| 6 | `GET /api/payments/checkout/{launchToken}` | `launchPaymentCheckout` | `x-gateway-scope: non-client` | Public token link; `text/html`, `Cache-Control: no-store` |
| 7 | `GET /api/payments/return` | `handlePaymentReturn` | `x-gateway-scope: non-client` | Public browser return; `text/html`; UX signal only |
| 8 | `POST /api/webhooks/payments/sepay` | `receiveSepayPaymentNotification` | `x-gateway-scope: non-client` | Provider IPN; security `sepayIpnSecret` (`X-Secret-Key`); reads the raw snake_case wire body (documentation-only schema `SepayIpnWirePayload`) and authenticates `X-Secret-Key` before parsing into the normalized `SepayIpnRequest` |
| 9 | `GET /api/landlord/payment-orders` | `listLandlordDepositReceipts` | `x-target-gateway: ILandlordPaymentGateway` | JWT (`LandlordPolicy`); `Succeeded` orders of caller-owned rooms only |
| 10 | `GET /api/admin/payment-orders` | `listAdminPaymentOrders` | `x-target-gateway: IAdminPaymentGateway` | JWT (`AdminPolicy`); offset paging |
| 11 | `GET /api/admin/payment-orders/{paymentOrderId}` | `getAdminPaymentOrder` | `x-target-gateway: IAdminPaymentGateway` | JWT (`AdminPolicy`); returns strong `ETag` |
| 12 | `POST /api/admin/payment-orders/{paymentOrderId}/resolve-review` | `resolvePaymentOrderReview` | `x-target-gateway: IAdminPaymentGateway` | JWT (`AdminPolicy`); strong `If-Match`; body `ResolvePaymentReviewRequest { action, note }` |

### 4. End-to-end sequence

```mermaid
sequenceDiagram
  autonumber
  actor Student
  participant App as MAUI app
  participant API as RRT API
  participant DB as SQLite
  participant Browser as System browser
  participant Sepay as SePay Payment Gateway Sandbox

  Student->>App: Tap pay deposit
  App->>API: POST /api/me/payment-orders with JWT and Idempotency-Key
  API->>DB: BEGIN IMMEDIATE transaction, validate active payer eligibility, room, holds and DepositVnd, insert PaymentOrder and Attempt 1 with launch token hash
  API-->>App: 201 PaymentOrder + ETag + short-lived launchUrl (raw token returned once)
  App->>Browser: Browser.Default.OpenAsync(launchUrl)
  Browser->>API: GET /api/payments/checkout/{launchToken}
  API->>DB: Validate LaunchTokenHash and TTL, mark Attempt Launched and Order Pending
  API-->>Browser: Minimal HTML with no-store headers auto-submitting HMAC-SHA256 signed form
  Browser->>Sepay: POST https://pay-sandbox.sepay.vn/v1/checkout/init
  Sepay-->>Browser: Hosted checkout page
  Student->>Sepay: Complete sandbox payment
  par Parallel IPN path
    Sepay->>API: POST /api/webhooks/payments/sepay with X-Secret-Key via Dev Tunnels
    API->>API: FixedTimeEquals auth on X-Secret-Key against the raw body (before any parsing), normalize whitelisted snake_case wire fields to SepayIpnRequest and PayloadSha256, dedupe
    API->>DB: BEGIN IMMEDIATE transaction, event Applied, Order Succeeded, Attempt Succeeded, Room Available to Rented, Notifications
    API-->>Sepay: 200 ack
    Note over API,DB: Post-commit FCM pushes to Student and Landlord
  and Browser return path
    Sepay-->>Browser: Redirect GET /api/payments/return
    Browser->>API: GET /api/payments/return
    API-->>Browser: HTML page triggering deep-link roomtorentradar://payments/return?orderId=...
    Browser-->>App: Deep link (UX signal only)
    App->>API: GET /api/me/payment-orders/{paymentOrderId}
    API-->>App: Server-authoritative status Succeeded
  end
```

The browser return/deep-link (`roomtorentradar://payments/return?orderId=...`) is a UX signal only. The MAUI app never treats the redirect or the browser success page as payment confirmation and always calls `GET /api/me/payment-orders/{paymentOrderId}` for the server-authoritative state. Payment state is not cached offline as truth (ADR-004).

Launch action lifecycle: the raw 256-bit launch token / `launchUrl` is returned once in the direct response that mints it — `201 createPaymentOrder` (attempt #1) or `200 createPaymentAttempt` (new attempt) — and is never stored (only SHA-256 `LaunchTokenHash`). Consequently `200 createPaymentOrder` idempotent replay, `getMyPaymentOrder`, and `cancelPaymentOrder` always return `checkoutAction: null`; the raw token cannot be reconstructed or reissued. If the response was lost, the browser closed, or the launcher TTL expired, the client calls `createPaymentAttempt` while the order is active (`Created`/`Pending`), before `ExpiresAtUtc`, and `AttemptCount < 3` to mint a new attempt and fresh launch action. A verified terminal failure for one attempt likewise marks only that attempt `Failed` and leaves the order active for a retry until the final allowed attempt fails or the provider reports an order-level terminal failure.

### 5. Payment state machine

Future Chặng A Domain enums (5; exact names, fixed order 1..N; register these in `ContractEnumsOpenApiSyncTests` in Chặng B):

| Domain enum | Values in order |
|---|---|
| `PaymentOrderStatus` (8) | 1 `Created`, 2 `Pending`, 3 `Succeeded`, 4 `Failed`, 5 `Cancelled`, 6 `Expired`, 7 `RequiresReview`, 8 `ResolvedOffline` |
| `PaymentAttemptStatus` (5) | 1 `Initiated`, 2 `Launched`, 3 `Succeeded`, 4 `Failed`, 5 `Expired` |
| `PaymentPurposeType` (1) | 1 `RoomDeposit` |
| `PaymentProvider` (2) | 1 `SepayGateway`, 2 `Mock` |
| `PaymentReviewResolutionAction` (2) | 1 `ConfirmSucceeded`, 2 `ResolveOffline` |

Contract value sets (fixed order in OpenAPI/ERD; not Chặng A Domain enums unless implemented as C# enums, in which case register them in `ContractEnumsOpenApiSyncTests` too):

| Contract value set | Values in order |
|---|---|
| `PaymentReviewReasonCode` (7) | 1 `AmountMismatch`, 2 `CurrencyMismatch`, 3 `LatePayment`, 4 `RoomUnavailable`, 5 `TransactionVoid`, 6 `UnmatchedReference`, 7 `ContradictoryEvidence` |
| `PaymentWebhookAuthenticationResult` (2) | 1 `Accepted`, 2 `Rejected` |
| `PaymentWebhookProcessingStatus` (6) | 1 `Received`, 2 `Applied`, 3 `DuplicateIgnored`, 4 `NeedsReview`, 5 `RejectedAuth`, 6 `UnmatchedOrder` |
| `PaymentCurrency` (1) | 1 `VND` |

```mermaid
stateDiagram-v2
  [*] --> Created: createPaymentOrder
  Created --> Pending: launcher form served or attempt created
  Created --> Succeeded: verified IPN or reconciliation match while active
  Pending --> Succeeded: verified IPN or reconciliation match while active
  Created --> Failed: order-level terminal failure or final 3rd attempt failed
  Pending --> Failed: order-level terminal failure or final 3rd attempt failed
  Created --> Cancelled: cancelPaymentOrder
  Created --> Expired: 15-minute hold elapsed
  Pending --> Cancelled: cancelPaymentOrder
  Pending --> Expired: 15-minute hold elapsed with grace
  Created --> RequiresReview: mismatch late void conflicting reference room unavailable or contradiction
  Pending --> RequiresReview: mismatch late void conflicting reference room unavailable or contradiction
  Expired --> RequiresReview: late verified payment
  Cancelled --> RequiresReview: late verified payment
  Failed --> RequiresReview: late or contradictory verified evidence
  Succeeded --> RequiresReview: TRANSACTION_VOID after success
  RequiresReview --> Succeeded: Admin ConfirmSucceeded
  RequiresReview --> ResolvedOffline: Admin ResolveOffline
```

Attempt-level terminal failure is not an order transition: a failed attempt marks only that attempt `Failed`; the order remains in `Created`/`Pending` (hold continues) while attempts and time remain.

#### Transition matrix

| From | Trigger / action | To | Actor / evidence | Concurrency | Side effects |
|---|---|---|---|---|---|
| (none) | `createPaymentOrder` | `Created` | Authenticated via `PaymentPayerPolicy` (role-agnostic; not `StudentPolicy`) + use-case payer eligibility: active `Student`/`Admin` allowed, `Landlord` → `403 PAYMENT_NOT_ALLOWED`, locked → `403 ACCOUNT_LOCKED`, anonymous → `401 UNAUTHORIZED`; room `Available`, `DepositVnd > 0`, owner verified/non-locked; `Idempotency-Key` + request fingerprint (`PurposeType`+`RoomId`) | No `If-Match`; new row `Version = 1`; replay same key+fingerprint returns `200` existing order with `checkoutAction: null` and no new hold/attempt | Snapshot `AmountVnd = Rooms.DepositVnd`, `Currency = VND`, `ExpiresAtUtc = CreatedAtUtc + 15 min`, `AttemptCount = 1`; insert `PaymentAttempt` #1 `Initiated` with `ProviderOrderRef = RTR-{OrderId12}-A1` and hashed launch token; `201` returns raw short-lived `checkoutAction.launchUrl` once (only SHA-256 `LaunchTokenHash` stored; raw token never persisted or re-served); local form signing/token creation only, no outbound provider call; partial unique holds on `RoomId` and `PayerUserId`; no notifications yet |
| `Created` | `launchPaymentCheckout` renders signed form / attempt launched (DB-only plus local form signing/token creation, no provider call) | `Pending` | System via valid `launchToken` hash + TTL | Attempt update + order status in one `BEGIN IMMEDIATE` transaction; `Version++` | `LaunchedAtUtc` set on attempt when form is served; `LaunchTokenExpiresAtUtc = min(now + 5 min, Order.ExpiresAtUtc)` expires only the launcher URL, not an already-launched attempt while the order is active; launch token hash stored, raw token never stored; does not invalidate earlier provider checkout pages or other attempts |
| `Created`, `Pending` | `createPaymentAttempt` (`AttemptCount < 3`, before `ExpiresAtUtc`) | `Pending` (advances `Created` → `Pending`; `Pending` unchanged) | Owner student via `PaymentPayerPolicy` + use-case eligibility; strong `If-Match` | Single `BEGIN IMMEDIATE` transaction; `Version++` and new ETag; earlier provider checkout pages remain valid | `AttemptCount++`; insert new `PaymentAttempt` `Initiated` with new `ProviderOrderRef = RTR-{OrderId12}-A{n}` and hashed launch token; returns fresh `checkoutAction` with raw `launchUrl` once (never stored or re-served); no new hold; no outbound provider call; earlier attempts unchanged |
| `Created` | `cancelPaymentOrder` | `Cancelled` | Owner student; strong `If-Match`; server checks provider order detail (not `CAPTURED`) | `BEGIN IMMEDIATE`; `Version++`; stale/weak `If-Match` → `412`, missing → `428`, race → `409` | `CancelledAtUtc` set; hold released; non-terminal attempts (`Initiated`/`Launched`) marked `Expired`; response `checkoutAction: null`; if provider already `CAPTURED` or order invalid → `409 PAYMENT_INVALID_STATE`; provider lookup unavailable → `503 PAYMENT_PROVIDER_UNAVAILABLE` (not `Failed`) |
| `Created` | Expiry sweep past `ExpiresAtUtc` | `Expired` | `PaymentReconciliationService` / clock | `BEGIN IMMEDIATE`; `Version++` | `ExpiredAtUtc` set; non-terminal attempts (`Initiated`/`Launched`) marked `Expired` when provider healthy (up to +5 min grace while provider unhealthy); late verified payment later → `RequiresReview` |
| `Created`, `Pending` | Verified IPN or reconciliation proof for this active order (`Created` or `Pending`): matches any attempt's `ProviderOrderRef`, `AmountVnd`, `Currency = VND`, transaction reference, room still `Available` | `Succeeded` | Authenticated provider IPN (`X-Secret-Key`) or trusted provider order-detail lookup | Single `BEGIN IMMEDIATE` transaction; `Version++`; unique accepted event key + version guard prevent double apply | `SucceededAtUtc` set once; matched attempt `Succeeded` (from `Initiated`/`Launched`) + `CompletedAtUtc` + `ProviderTransactionRef`; other non-terminal attempts (`Initiated`/`Launched`) marked `Expired`; `Rooms.Status` `Available → Rented` + room `Version++`; `Notifications`: `DepositPaymentSucceeded` to Student and `RoomDepositReceived` to Landlord (`targetType = PaymentOrder`); post-commit FCM pushes |
| `Created`, `Pending` | Verified terminal provider failure for a matched attempt (not the final-attempt failure and not an order-level failure) | unchanged (`Created` stays `Created`; `Pending` stays `Pending`) | Provider event/lookup for the attempt; never inferred from timeout alone | `BEGIN IMMEDIATE`; only the matched attempt row is updated; order row and hold unchanged | Matched `PaymentAttempt` (`Initiated`/`Launched`) → `Failed` (`CompletedAtUtc`, normalized `FailureCode`); other attempts unchanged; hold continues; order stays active while attempts and time remain; student may retry via `createPaymentAttempt`; timeout never marks `Failed` |
| `Created`, `Pending` | Verified terminal provider failure for the ORDER itself, OR final allowed attempt (`AttemptNumber = 3`) fails and no further attempts remain | `Failed` | Provider event/lookup for the order/attempt; never inferred from timeout alone | `BEGIN IMMEDIATE`; `Version++` | `FailedAtUtc` set; failed attempt `Failed`; other non-terminal attempts (`Initiated`/`Launched`) marked `Expired`; hold released; history retained; no further attempts |
| `Pending` | `cancelPaymentOrder` | `Cancelled` | Owner student; strong `If-Match`; provider order detail not `CAPTURED` | `BEGIN IMMEDIATE`; `Version++` | `CancelledAtUtc` set; hold released; non-terminal attempts (`Initiated`/`Launched`) marked `Expired`; response `checkoutAction: null`; if provider already `CAPTURED` or state invalid → `409 PAYMENT_INVALID_STATE`; provider order-detail lookup unavailable → `503 PAYMENT_PROVIDER_UNAVAILABLE` (not `Failed`) |
| `Pending` | Expiry at `ExpiresAtUtc`, with up to +5 min grace while provider returns 5xx/timeout | `Expired` | `PaymentReconciliationService` / clock | `BEGIN IMMEDIATE`; `Version++` | `ExpiredAtUtc` set; non-terminal attempts (`Initiated`/`Launched`) marked `Expired` when provider healthy; late money still caught as `RequiresReview` |
| `Created`, `Pending` | Authenticated IPN/reconciliation for a correlated known order with amount/currency mismatch, conflicting order/attempt references or conflicting transaction reference, late payment, room unavailable, or contradictory evidence | `RequiresReview` | Server / provider evidence (known order) | `Version++` | `ReviewReasonCode` set from whitelist (including `UnmatchedReference` for known-order conflicting references); webhook event `NeedsReview`; attempts frozen unchanged; no room change; no success notifications; future `DepositPaymentRequiresReview` to Admin |
| `Expired`, `Cancelled`, `Failed` | Late verified payment after terminal order state | `RequiresReview` | Authenticated IPN or reconciliation evidence | `Version++` | `ReviewReasonCode = LatePayment` (or contradiction/conflicting reference); event `NeedsReview`; attempts frozen unchanged; never silently becomes `Succeeded` |
| `Succeeded` | `TRANSACTION_VOID` after success | `RequiresReview` | Authenticated provider event/reconciliation | `Version++` | `ReviewReasonCode = TransactionVoid`; history and `SucceededAtUtc` retained; room remains `Rented` (no automatic revert); attempt stays `Succeeded`; `ConfirmSucceeded` is never allowed (`ReviewReasonCode = TransactionVoid` is excluded, even if the room later becomes `Available`; `409 PAYMENT_INVALID_STATE`) — only `ResolveOffline` resolves it (manual refund outside system; room changes only through normal landlord/room moderation flow) |
| `RequiresReview` | `resolvePaymentOrderReview` with `ConfirmSucceeded` | `Succeeded` | Admin (`AdminPolicy`); strong `If-Match`; only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room still `Available`, and no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId` (checked inside the same `BEGIN IMMEDIATE`) | `BEGIN IMMEDIATE`; `Version++` | Same atomic effect as verified success: order `Succeeded`; matched attempt `Succeeded` (including from `Expired`/`Failed` when review was triggered by late/contradictory evidence); other non-terminal attempts `Expired`; room `Available → Rented`; notifications/push; records `ReviewedByUserId`, `ReviewedAtUtc`, `ReviewResolutionNote`, `Version++`; resilient post-commit `AuditLogs` + `DepositReviewResolved` notification; invalid state/evidence/`TransactionVoid` review (even if room later `Available`)/competing active hold → `409 PAYMENT_INVALID_STATE` |
| `RequiresReview` | `resolvePaymentOrderReview` with `ResolveOffline` | `ResolvedOffline` | Admin (`AdminPolicy`); strong `If-Match`; trimmed `note` 5–500 chars required | `BEGIN IMMEDIATE`; `Version++` | Manual refund happens outside the system; attempts stay unchanged; records `ReviewedByUserId`, `ReviewedAtUtc`, `ReviewResolutionNote`, `Version++`; resilient post-commit `AuditLogs`; `DepositReviewResolved` notification; no room mutation; mandatory resolution for `TransactionVoid` review evidence (even if room later `Available`); invalid note/action → `400 VALIDATION_FAILED` |

Invariants:

- `Succeeded` is reachable only from authenticated verified evidence (or an Admin `ConfirmSucceeded` on `RequiresReview`) for an active order (`Created` or `Pending`) matching any attempt's `ProviderOrderRef`, `AmountVnd`, `Currency = VND`, and transaction reference; redirects, user commands, unverified payloads, and unknown-order references never set it. Launcher token TTL expires only the launcher URL and never moves an already-launched attempt to `Expired` while the order is active.
- The raw launch token (`checkoutAction.launchUrl`) is returned only once, in the direct responses that mint it — `201 createPaymentOrder` (attempt #1) and `200 createPaymentAttempt` (new attempt); only SHA-256 `LaunchTokenHash` is stored. `200 createPaymentOrder` idempotent replay, `getMyPaymentOrder`, and `cancelPaymentOrder` always return `checkoutAction: null`; a client needing a new launcher after replay or a lost response calls `createPaymentAttempt` while the order is active/unexpired and `AttemptCount < 3`; old raw tokens cannot be reissued.
- Attempt failure is separated from order failure: a verified terminal provider failure for a matched attempt marks only that attempt `Failed`; the order stays active (`Created`/`Pending`) while `AttemptCount < 3` and before `ExpiresAtUtc`, the hold continues, and the student may retry via `createPaymentAttempt`. The order becomes `Failed` only when the provider reports a verified terminal failure for the order itself, or when the final allowed attempt (`AttemptNumber = 3`) fails and no attempts remain; then `FailedAtUtc` is set, the failed attempt is `Failed`, other non-terminal attempts (`Initiated`/`Launched`) are marked `Expired`, the hold is released, history is retained, and no further attempts are allowed. Timeouts never mark an attempt or the order `Failed`.
- `SucceededAtUtc` is assigned once; duplicate events are idempotent no-ops.
- No transition from `Succeeded` to `Pending`, `Failed`, `Cancelled`, or `Expired`; `ResolvedOffline` and `Succeeded` never return to active states.
- A room moves `Available → Rented` exactly once, in the same transaction that sets `Succeeded`; if the room is not `Available`, the order becomes `RequiresReview` instead. `ConfirmSucceeded` additionally requires `ReviewReasonCode != TransactionVoid` and no other active (`Created`/`Pending`) `PaymentOrder` for the same `RoomId`, checked inside the same `BEGIN IMMEDIATE` transaction (else `409 PAYMENT_INVALID_STATE`); a `TransactionVoid` review can only be resolved via `ResolveOffline`, even if the room later becomes `Available` through normal landlord/room moderation flow.
- Every `PaymentOrder` mutation increments `Version`; an attempt-only terminal failure updates only the matched `PaymentAttempt` row and leaves the order row/`Version` unchanged; `Succeeded` triggered by duplicate IPN/IPN + reconciliation race applies once.
- Refund does not erase history: manual refund via `ResolveOffline` keeps the order and webhook evidence intact; after `TRANSACTION_VOID` following `Succeeded` the room remains `Rented` (no automatic revert) and only `ResolveOffline` resolves the review.

Attempt status lifecycle: `Initiated → Launched` when the launcher form is served; `Initiated/Launched → Succeeded` on verified success; `Initiated/Launched → Failed` on verified terminal provider failure for that attempt (marks only that attempt `Failed`; the order stays active unless it is the final allowed attempt `AttemptNumber = 3` failure or a verified order-level failure, per the matrix); non-terminal attempts (`Initiated`/`Launched`) `→ Expired` when the order transitions to `Expired`/`Cancelled`/`Failed` without success, or when another attempt or `ConfirmSucceeded` succeeds. `Succeeded` is terminal (never `→ Failed`). A launcher token TTL expires only the launcher link, not an already-launched attempt while the order is active, and creating a new attempt does not invalidate earlier provider checkout pages: verified success for an active order (`Created`/`Pending`) matching any attempt's `ProviderOrderRef` marks that matched attempt `Succeeded` and other non-terminal attempts `Expired`. On `RequiresReview` attempts are frozen unchanged; on Admin `ConfirmSucceeded` the matched attempt becomes `Succeeded` (including from `Expired`/`Failed` when review was triggered by late/contradictory evidence) and other non-terminal attempts become `Expired`; on `ResolveOffline` attempts stay unchanged; `TRANSACTION_VOID` after `Succeeded` keeps the attempt `Succeeded`. Each attempt has `ProviderOrderRef = RTR-{first 12 chars of PaymentOrder.Id}-A{attemptNumber}`, `AttemptNumber` 1..3, and at most one attempt is created per `createPaymentAttempt` call (`createPaymentAttempt` performs DB-only plus local form signing/token creation and makes no provider call); the 4th attempt returns `409 PAYMENT_ATTEMPT_LIMIT_REACHED`.

`ReviewReasonCode` whitelist (nullable unless in `RequiresReview`): `AmountMismatch`, `CurrencyMismatch`, `LatePayment`, `RoomUnavailable`, `TransactionVoid`, `UnmatchedReference`, `ContradictoryEvidence`. `RequiresReview` + `UnmatchedReference` is reserved for a correlated known order whose evidence conflicts with its known attempt/order references (or conflicting transaction reference); an unknown order reference (no `PaymentOrder`/`PaymentAttempt` matches `ProviderOrderRef`/transaction) appends an accepted `PaymentWebhookEvents` row with `PaymentOrderId = NULL`, `PaymentAttemptId = NULL`, `ProcessingStatus = UnmatchedOrder`, `NoteCode = UnmatchedReference`, and returns `200` ack with `paymentOrderId = null` and no order/room/notification mutation.

### 6. Edge cases

| # | Scenario | Expected behaviour |
|---:|---|---|
| 1 | Double-click create with the same `Idempotency-Key` and same fingerprint (`PurposeType` + `RoomId`) | Returns the existing order with `200` and `checkoutAction: null`; no duplicate order, hold, or attempt. Only `LaunchTokenHash` is stored, so the raw launch URL is never re-served; a client needing a new launcher calls `createPaymentAttempt` (order active/unexpired, `AttemptCount < 3`); the old raw token cannot be reissued. |
| 2 | Same key with a different room/fingerprint | `409 PAYMENT_IDEMPOTENCY_CONFLICT`; existing order unchanged. |
| 3 | Second student creates an order for a room already held | `409 ROOM_DEPOSIT_IN_PROGRESS` (partial unique `UX_PaymentOrders_ActiveRoomHold`). |
| 4 | Same student creates an order for a second room while an active order exists | `409 ACTIVE_PAYMENT_ORDER_EXISTS` (partial unique `UX_PaymentOrders_ActivePayerHold`). |
| 5 | User closes the browser before returning | Order stays `Created`/`Pending` until expiry; a launched attempt remains active even if the launcher link TTL passes or a newer attempt is created; an expired launcher link or a lost launch response (`checkoutAction: null` is returned by replay/GET/cancel) requires a new attempt via `createPaymentAttempt` (old raw token cannot be reissued); reconciliation checks provider and recovers a `CAPTURED` payment; app re-queries `GET /api/me/payment-orders/{id}` (whose `checkoutAction` is always `null`). |
| 6 | Return deep-link arrives before the IPN | App does not trust the return; `GET /api/me/payment-orders/{id}` shows `Pending` until verified IPN or reconciliation and returns `checkoutAction: null` (only `LaunchTokenHash` is stored; raw launch URL is never re-served); UI keeps waiting/verifying. |
| 7 | Duplicate IPN with the same `(Provider, ProviderEventKey)` | `200` ack with `ProcessingStatus = DuplicateIgnored`; no state or notification change. |
| 8 | Two concurrent IPNs for the same order | Unique accepted event key + `BEGIN IMMEDIATE` transaction: exactly one applies `Succeeded`/room/notifications; the other is treated as duplicate; no double effect. |
| 9 | IPN with missing or wrong `X-Secret-Key` (including empty, malformed or snake_case wire bodies) | `401`; the controller reads the raw body and checks `X-Secret-Key` with `FixedTimeEquals` before any parsing/model binding, so no framework `400 VALIDATION_FAILED` can pre-empt authentication; `PaymentWebhookEvents` row recorded with `AuthenticationResult = Rejected`, `ProcessingStatus = RejectedAuth` and `PayloadSha256` without raw payload/headers; `ProviderEventKey` may be `NULL` when an unauthenticated payload has no parseable event id (partial unique dedupe applies only to `Accepted` rows); no payment state change. |
| 10 | Valid IPN auth but amount or currency mismatch | `RequiresReview` with `AmountMismatch` / `CurrencyMismatch`; never `Succeeded`; event `NeedsReview`. |
| 11 | Student cancels early but SePay already captured the payment | Server checks provider order detail; sees `CAPTURED`; cancel returns `409 PAYMENT_INVALID_STATE`; order is not `Cancelled`. |
| 12 | Dev Tunnel was down when IPN fired | `PaymentReconciliationService` polls provider order detail every 60 s, finds `CAPTURED`, applies verified success atomically (`Succeeded` + room + notifications). |
| 13 | Money arrives after order is `Expired`/`Cancelled`/`Failed` | Order moves to `RequiresReview` with `LatePayment`; Admin resolves; no silent success or lost evidence. |
| 14 | `TRANSACTION_VOID` arrives after `Succeeded` | Order moves to `RequiresReview` with `TransactionVoid`; history/`SucceededAtUtc` retained; room remains `Rented` (no automatic revert; room changes only through normal landlord/room moderation flow); attempt stays `Succeeded`; `ReviewReasonCode = TransactionVoid` is always excluded from `ConfirmSucceeded` eligibility (`409 PAYMENT_INVALID_STATE`) even if the room later becomes `Available` through normal moderation; only `ResolveOffline` resolves it (manual refund outside system). |
| 15 | Admin resolves review: `ConfirmSucceeded` vs `ResolveOffline` | `ConfirmSucceeded` only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room still `Available`, AND no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId` (checked inside the same `BEGIN IMMEDIATE`; else `409 PAYMENT_INVALID_STATE`; a `TransactionVoid` review is rejected even if the room later becomes `Available`); matched attempt becomes `Succeeded` (including from `Expired`/`Failed` when late/contradictory review) and other non-terminal attempts become `Expired`; `ResolveOffline` requires trimmed note 5–500 chars, leaves attempts unchanged, records manual refund outside system; other action/state → `400 VALIDATION_FAILED` or `409 PAYMENT_INVALID_STATE`. |
| 16 | Student requests a 4th attempt | `409 PAYMENT_ATTEMPT_LIMIT_REACHED`; original `AttemptCount` and attempts unchanged. |
| 17 | Provider returns 5xx/timeout during cancel lookup or reconciliation; browser checkout/init fails | Cancel order-detail lookup → `503 PAYMENT_PROVIDER_UNAVAILABLE`; reconciliation grants up to +5 min grace while provider is unhealthy and never marks attempt/order `Failed` from timeout alone (order stays `Created`/`Pending`); browser checkout/init failure stays on the provider page, never marks `Failed` and never changes server state (`createPaymentOrder`/`createPaymentAttempt` make no provider call and never return 503). Verified terminal failure rules: a failure for one matched attempt marks only that attempt `Failed` and the order stays active while attempts/time remain; the order becomes `Failed` only on verified order-level terminal failure or final allowed attempt (`AttemptNumber = 3`) failure, releasing the hold and expiring other non-terminal attempts. |
| 18 | Another user's order id is requested; Landlord creates; anonymous; locked account | `404 NOT_FOUND` (anti-IDOR); student payment endpoints authorize via `PaymentPayerPolicy` then use-case eligibility returns `403 PAYMENT_NOT_ALLOWED` for `Landlord` (not middleware `FORBIDDEN`); `401 UNAUTHORIZED`; `403 ACCOUNT_LOCKED`. |
| 19 | Concurrent Admin resolve or stale/weak `If-Match` | Missing `If-Match` → `428 IF_MATCH_REQUIRED`; stale/weak → `412 ETAG_MISMATCH`; concurrent DB write → `409 CONCURRENCY_CONFLICT`. |
| 20 | Launch token expired, guessed, or order no longer active | `404 PAYMENT_LAUNCH_TOKEN_INVALID` (`application/problem+json` `ProblemDetails`); response has `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, CSP `form-action`; no secret or raw provider data leaked; token expiry only invalidates the launcher link, not an already-launched attempt while the order is active. Raw launch URL is returned once on creation and never stored/re-served by GET/replay/cancel; recovery uses `createPaymentAttempt` (old raw token cannot be reissued). |
| 21 | Student completes payment via an earlier attempt after launcher token TTL or after creating a newer attempt while the order is still active | Order `Succeeded`; matched attempt `Succeeded` (from `Initiated`/`Launched`); other non-terminal attempts `Expired`; launcher token TTL only invalidated the launcher link and did not expire the attempt or invalidate the already-opened provider checkout page. |
| 22 | Authenticated IPN references an unknown order (no `PaymentOrder`/`PaymentAttempt` matches `ProviderOrderRef`/transaction) | Accepted append-only `PaymentWebhookEvents` row with `PaymentOrderId = NULL`, `PaymentAttemptId = NULL`, `ProcessingStatus = UnmatchedOrder`, normalized fields + `PayloadSha256` only, `NoteCode = UnmatchedReference`; `200 SepayIpnAckDto` with `received: true`, `processingStatus: UnmatchedOrder`, `paymentOrderId: null`; no order/room/notification mutation; evidence retained; never silently `Succeeded`. |
| 23 | Verified terminal provider failure for one attempt (not the final attempt) vs final attempt / order-level failure | Attempt failure: matched attempt (`Initiated`/`Launched`) → `Failed`; other attempts unchanged; order stays `Created`/`Pending`, `FailedAtUtc` unset, hold continues, student may retry via `createPaymentAttempt` while `AttemptCount < 3` and before `ExpiresAtUtc`. Final attempt (`AttemptNumber = 3`) failure or verified order-level terminal failure: order → `Failed`, `FailedAtUtc` set, failed attempt `Failed`, other non-terminal attempts `Expired`, hold released, history retained, no further attempts. Timeouts never mark attempt/order `Failed`. |

### 7. Data model and transaction boundaries summary

Canonical tables and columns live in [erd.md](../erd.md) §4.24–4.26:

- `PaymentOrders` — aggregate root with `Version`, payer/room FKs `ON DELETE RESTRICT`, snapshot `AmountVnd`/`Currency`, provider/status whitelists, idempotency key + request fingerprint, review fields, partial unique holds for active room and active payer, unique `(PayerUserId, IdempotencyKey)`.
- `PaymentAttempts` — owned entity per try, unique `(PaymentOrderId, AttemptNumber)`, unique `(Provider, ProviderOrderRef)`, partial unique `(Provider, ProviderTransactionRef)`, unique `LaunchTokenHash`.
- `PaymentWebhookEvents` — append-only audit without `Version`, partial unique `(Provider, ProviderEventKey) WHERE AuthenticationResult = 'Accepted'`; `ProviderEventKey` is nullable on Rejected/RejectedAuth rows when the unauthenticated payload has no parseable event id; stores only whitelisted normalized fields plus `PayloadSha256`; unknown-order accepted events use null `PaymentOrderId`/`PaymentAttemptId`, `ProcessingStatus = UnmatchedOrder`, `NoteCode = UnmatchedReference`.

Every payment write path uses SQLite `BEGIN IMMEDIATE` plus `Version` optimistic concurrency / accepted-event unique keys / partial unique guards — create order, create attempt, launcher state update, cancel, expiry sweep, verified success (IPN/reconciliation), attempt-level failure, order-level failure, and admin resolve. The three numbered items below are the main multi-aggregate transaction boundaries (also in erd.md §4.27):

1. **Create order:** after JWT `PaymentPayerPolicy` authentication (role-agnostic, not role-filtering `StudentPolicy`), inside one `BEGIN IMMEDIATE` transaction validate active payer eligibility (`Student`/`Admin` allowed; `Landlord` → `403 PAYMENT_NOT_ALLOWED`; locked → `403 ACCOUNT_LOCKED`) / holds / idempotency, snapshot room deposit, insert `PaymentOrders` (`Created`, `Version = 1`, `AttemptCount = 1`) and `PaymentAttempts` #1 (`Initiated`, hashed launch token) using local form signing/token creation only (no outbound provider call); partial unique indexes enforce one active order per room and per payer. `201` returns the raw short-lived `checkoutAction.launchUrl` once; only SHA-256 `LaunchTokenHash` is stored, `200` replay returns `checkoutAction: null`, and recovery uses `createPaymentAttempt`.
2. **Apply verified success (IPN or reconciliation):** for an active order (`Created`/`Pending`) matching any attempt's `ProviderOrderRef`, insert accepted webhook event, update `PaymentOrders → Succeeded` (`SucceededAtUtc` set once), update the matched `PaymentAttempts → Succeeded` (from `Initiated`/`Launched`), mark other non-terminal attempts `Expired`, update `Rooms` `Available → Rented` (`Version++`), insert `Notifications` for Student and Landlord — all atomically; post-commit FCM pushes and audit logging are best-effort after commit. Idempotent via accepted event unique key and order version/status guard. If the room is not `Available`, the same transaction records `RequiresReview` instead. Unknown-order evidence is recorded as an accepted `UnmatchedOrder` event/ack with null order/attempt and no order/room/notification mutation.
3. **Admin resolve:** update `PaymentOrders` (status `Succeeded` or `ResolvedOffline`, review metadata, `Version++`); for `ConfirmSucceeded` (allowed only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room still `Available`, and no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId`, all checked inside the same `BEGIN IMMEDIATE`; else `409 PAYMENT_INVALID_STATE`), apply the same atomic success effects (matched attempt `Succeeded` including from `Expired`/`Failed` on review, other non-terminal attempts `Expired`, room `Available → Rented`, notifications) in one transaction; `ResolveOffline` leaves attempts unchanged and performs no room mutation (and is the only resolution after `TRANSACTION_VOID` following `Succeeded`, even if the room later becomes `Available`, with room remaining `Rented` and no automatic revert). Then write a resilient post-commit `AuditLogs` entry and notification.

Other single-aggregate payment writes each run in one `BEGIN IMMEDIATE` transaction with `Version`/unique guards: `createPaymentAttempt` increments `AttemptCount`, inserts the new `Initiated` attempt with new `ProviderOrderRef` and hashed launch token, advances `Created` → `Pending` (or keeps `Pending`), and increments `Version` (new ETag); the launcher state update marks the attempt `Launched` and order `Pending`; `cancelPaymentOrder` updates the order `Cancelled`, marks non-terminal attempts `Expired`, releases the hold, and increments `Version`; the expiry sweep updates the order `Expired` and non-terminal attempts `Expired` when the provider is healthy; an attempt-level terminal failure updates only the matched attempt row (`Failed`, `CompletedAtUtc`, normalized `FailureCode`) leaving the order row/hold unchanged; an order-level failure or final allowed attempt (`AttemptNumber = 3`) failure sets `FailedAtUtc`, marks the failed attempt `Failed`, marks other non-terminal attempts `Expired`, releases the hold, and increments `Version`.

Never store raw JSON bodies, HTTP headers, secrets, `card_number`, or `card_holder_name` in `PaymentWebhookEvents`, logs, or client DTOs (zero PII).

### 8. Security, configuration and reconciliation

| Configuration key | Default / example | Purpose | Fail-fast outside Development |
|---|---|---|---|
| `Payments:UseMockProvider` | `false` | Selects `MockPaymentProviderAdapter` only in Development/CI | `true` is rejected outside Development |
| `Payments:MerchantId` | — (secret/config) | SePay merchant identifier | Missing → startup fails |
| `Payments:CheckoutSecretKey` | — (secret) | HMAC-SHA256 signing of the browser-submitted checkout form | Missing → startup fails |
| `Payments:IpnSecretKey` | — (secret) | `X-Secret-Key` IPN authentication; distinct from checkout key | Missing → startup fails |
| `Payments:CheckoutInitUrl` | `https://pay-sandbox.sepay.vn/v1/checkout/init` | Browser auto-submit action for the locally signed checkout form | Missing → startup fails |
| `Payments:OrderApiBaseUrl` | `https://pgapi-sandbox.sepay.vn` | Order-detail lookup base for cancel and reconciliation (`/v1/order/detail/{order_invoice_number}`) | Missing → startup fails |
| `Payments:PublicBaseUrl` | — (Dev Tunnels HTTPS in Demo, ADR-013) | Public HTTPS base for IPN/return URLs | Missing → startup fails |

Security controls:

- **IPN wire vs normalized boundary (BR-PAY-09, ADR-012 §1):** the webhook controller reads the raw request body and never model-binds it to `SepayIpnRequest` or any validated camelCase DTO, so ASP.NET Core model binding can never reject an unauthenticated request with `400 VALIDATION_FAILED` before the `X-Secret-Key` check. Step 1 is always `X-Secret-Key` authentication against the raw body with `CryptographicOperations.FixedTimeEquals` (invalid/missing → `401` + `Rejected`/`RejectedAuth` even for empty, malformed or snake_case bodies). Step 2 runs only after successful authentication: `SepayPaymentGatewayAdapter` parses the SePay snake_case wire JSON and normalizes whitelisted fields into the internal camelCase `SepayIpnRequest` — the proposed OpenAPI documents the provider body as the documentation-only snake_case `SepayIpnWirePayload` and the normalized projection as `SepayIpnRequest` (never the HTTP wire format):

  | SePay wire field (snake_case) | Normalized `SepayIpnRequest` field | Rule |
  |---|---|---|
  | `notification_type` | `notificationType` | whitelist `ORDER_PAID` / `TRANSACTION_VOID` |
  | `order.order_invoice_number` | `order.orderInvoiceNumber` | matches `PaymentAttempt.ProviderOrderRef` |
  | `order.order_amount` | `order.orderAmount` | `ReportedAmountRaw`; compared server-side with `PaymentOrder.AmountVnd` |
  | `order.order_currency` | `order.orderCurrency` | must equal `VND` |
  | `order.order_status` | `order.orderStatus` | normalized provider order status, e.g. `CAPTURED` |
  | `transaction.transaction_id` | `transaction.transactionId` | `ProviderTransactionRef` |
  | `transaction.transaction_status` | `transaction.transactionStatus` | normalized provider transaction status, e.g. `APPROVED` |
  | `transaction.transaction_amount` | `transaction.transactionAmount` | compared server-side with `PaymentOrder.AmountVnd` |
  | `transaction.transaction_currency` | `transaction.transactionCurrency` | must equal `VND` |
  | `notification_type` + provider order/transaction identifiers + normalized evidence | `notificationId` | no top-level wire event id exists; the adapter derives a stable SHA-256 fingerprint of the notification type, invoice, transaction ID and normalized order/transaction amounts, currencies and statuses (trimmed/normalized; timestamps and non-whitelisted fields excluded). Identical semantic replay shares the key for `(Provider, ProviderEventKey)` dedupe; changed amount/currency/status yields a distinct key so contradictory evidence is retained and evaluated instead of being hidden as a duplicate |

  Non-whitelisted wire fields (`card_number`, `card_holder_name`, `card_expiry`, `card_brand`, `customer`, `user_agent`, `ip_address`, `order_description`, `custom_data`, …) are discarded during normalization and never stored or logged. In the proposed OpenAPI, `ContractsOpenApiSyncTests` compares only `Ports.Contracts` records to same-named schemas: the normalized camelCase `SepayIpnRequest`/`SepayIpnOrderDto`/`SepayIpnTransactionDto` records match their schemas, while the documentation-only snake_case wire schemas (`SepayIpnWirePayload` and children) intentionally have no `Ports.Contracts` record so the test scan ignores them (recorded in `x-runtime-sync-delta`).
- IPN authentication compares `X-Secret-Key` with `IpnSecretKey` using `CryptographicOperations.FixedTimeEquals`; invalid/missing returns `401` and writes a rejected event row (`AuthenticationResult = Rejected`, `ProcessingStatus = RejectedAuth`) with no state change. Rejected-auth rows may store `ProviderEventKey = NULL` when the unauthenticated payload has no parseable event id and still record `Rejected`/`RejectedAuth` + `PayloadSha256` without raw payload or headers.
- `launchToken` is a 256-bit cryptographically random value encoded as base64url (43 chars). Only `LaunchTokenHash` (SHA-256 hex) is stored; the raw launch URL (`checkoutAction.launchUrl`) is returned once only in `201 createPaymentOrder` (attempt #1) and `200 createPaymentAttempt` (new attempt) and is never persisted or re-served. `200` idempotent replay, `getMyPaymentOrder`, and `cancelPaymentOrder` always return `checkoutAction: null`; a client needing a new launcher calls `createPaymentAttempt` while the order is active/unexpired and `AttemptCount < 3`; old raw tokens cannot be reissued. TTL = `min(5 min, Order.ExpiresAtUtc)` expires only the launcher URL and never marks an already-launched attempt `Expired` while the order is active. The launcher HTML is minimal, carries `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, and a CSP with `form-action` restricted to the configured SePay checkout origin; it contains no secret, only the signed form fields required for the attempt. MAUI opens `launchUrl` with the system browser (`Browser.Default.OpenAsync`). Expired/invalid token → `404 PAYMENT_LAUNCH_TOKEN_INVALID` (`application/problem+json` `ProblemDetails`) with the same no-store/referrer/CSP headers.
- Student payment endpoints (`createPaymentOrder`, `listMyPaymentOrders`, `getMyPaymentOrder`, `createPaymentAttempt`, `cancelPaymentOrder`) use future `PaymentPayerPolicy` (authenticated JWT, role-agnostic, equivalent to `RequireAuthenticatedUser`) plus use-case payer eligibility: active `Student`/`Admin` allowed, `Landlord` → `403 PAYMENT_NOT_ALLOWED`, locked account → `403 ACCOUNT_LOCKED`, anonymous → `401 UNAUTHORIZED`. Role-filtering `StudentPolicy` is not used because it would reject a `Landlord` in middleware as `403 FORBIDDEN` before the use case could return `PAYMENT_NOT_ALLOWED`.
- Strong `ETag`/`If-Match` concurrency applies to `createPaymentAttempt`, `cancelPaymentOrder`, and `resolvePaymentOrderReview`: missing header → `428 IF_MATCH_REQUIRED`; stale/weak/malformed → `412 ETAG_MISMATCH`; DB race → `409 CONCURRENCY_CONFLICT` (ADR-012).
- Student operations are scoped to JWT `sub`; another user's order returns `404 NOT_FOUND`. Landlord receipts (`listLandlordDepositReceipts`) return only `Succeeded` orders for caller-owned rooms projected through `LandlordDepositReceiptDto`, omitting payer PII, card/provider internals, and raw payloads. Admin endpoints require `AdminPolicy`. List endpoints use offset paging (`PageNumber`/`PageSize`, max 50).
- Payment endpoints are rate-limited (`429 RATE_LIMITED`) in line with the global/user limits; payment secrets are never logged or returned to the client. Structured logs correlate `paymentOrderId`, `correlationId`, and provider event key without secrets/PII.
- Notification additions (future Chặng B): append `NotificationType` values `DepositPaymentSucceeded`, `RoomDepositReceived`, `DepositPaymentRequiresReview`, `DepositReviewResolved`, and add `NotificationTargetType` value `PaymentOrder`; texts are rendered in the recipient's `PreferredLanguage` (EN/VI, BR-I18N-04) with post-commit FCM pushes.

New `ProblemCodes` and HTTP status mapping (existing codes are reused for validation/auth/role/not-found/account-locked/ETag/concurrency/rate-limit):

| ProblemCode | HTTP status | Meaning |
|---|---:|---|
| `ROOM_NOT_DEPOSITABLE` | 409 | Room not `Available`, `DepositVnd <= 0`, or owner not verified/non-locked |
| `ROOM_DEPOSIT_IN_PROGRESS` | 409 | Another active order holds the room |
| `ACTIVE_PAYMENT_ORDER_EXISTS` | 409 | Payer already has an active order |
| `PAYMENT_IDEMPOTENCY_CONFLICT` | 409 | Same `Idempotency-Key` with a different request fingerprint |
| `PAYMENT_INVALID_PURPOSE` | 400 | `PurposeType` bound as raw string and explicitly whitelisted via `Enum.IsDefined` against `PaymentPurposeType` before enum mapping; unknown/unsupported value (not generic `VALIDATION_FAILED`) |
| `PAYMENT_NOT_ALLOWED` | 403 | Payer role/account not allowed (e.g. `Landlord`) returned by use-case payer eligibility after `PaymentPayerPolicy` (not role-filtering `StudentPolicy`/middleware `FORBIDDEN`) |
| `PAYMENT_INVALID_STATE` | 409 | Transition/cancel/resolve invalid in current state (e.g. provider `CAPTURED`, `ConfirmSucceeded` with `ReviewReasonCode = TransactionVoid` even if the room later becomes `Available`, room unavailable/competing active hold/mismatched amount or currency, or after `TRANSACTION_VOID` following `Succeeded`) |
| `PAYMENT_ATTEMPT_LIMIT_REACHED` | 409 | Order already has 3 payment attempts |
| `PAYMENT_PROVIDER_UNAVAILABLE` | 503 | Provider order-detail lookup/reconciliation unavailable (timeout or 5xx); cancel returns 503; checkout init is local form signing with no provider call; timeout never marks `Failed` |
| `PAYMENT_LAUNCH_TOKEN_INVALID` | 404 | Launch token unknown, expired, or order not launchable; `application/problem+json` with no-store/referrer/CSP headers |

Reused codes: `VALIDATION_FAILED` (400), `UNAUTHORIZED` (401), `FORBIDDEN` (403), `NOT_FOUND` (404), `ACCOUNT_LOCKED` (403), `ETAG_MISMATCH` (412), `IF_MATCH_REQUIRED` (428), `CONCURRENCY_CONFLICT` (409), `RATE_LIMITED` (429).

Chặng B exception mapping (aligned with system-architecture §7.2): `PaymentConflictException` → 409 (`ROOM_NOT_DEPOSITABLE`, `ROOM_DEPOSIT_IN_PROGRESS`, `ACTIVE_PAYMENT_ORDER_EXISTS`, `PAYMENT_IDEMPOTENCY_CONFLICT`, `PAYMENT_ATTEMPT_LIMIT_REACHED`, `PAYMENT_INVALID_STATE`); `PaymentNotAllowedException` → 403 `PAYMENT_NOT_ALLOWED`; `DomainValidationException` with code `PAYMENT_INVALID_PURPOSE` → 400; `PaymentLaunchTokenInvalidException` → 404 `PAYMENT_LAUNCH_TOKEN_INVALID`; `PaymentProviderUnavailableException` → 503 `PAYMENT_PROVIDER_UNAVAILABLE`.

`PaymentReconciliationService` (`BackgroundService`):

- Runs every 60 seconds; queries provider order detail for active (`Created`/`Pending`) and unverified orders (including stale launch tokens/attempts) whose snapshotted `Provider` matches the currently configured provider; active orders of another provider are left untouched for manual cleanup.
- Recovers a `CAPTURED` payment missed while the Dev Tunnel was down by applying the same verified-success transaction as IPN: matches any attempt's `ProviderOrderRef`, marks the matched attempt `Succeeded`, other non-terminal attempts `Expired`, and applies the atomic order/room/notification effects.
- Expires active orders past the 15-minute hold (`Expired`, `ExpiredAtUtc`) and marks non-terminal attempts (`Initiated`/`Launched`) `Expired` when the provider is healthy; grants up to +5 minutes grace while the provider returns 5xx/timeout and never marks an order or attempt `Failed` from a timeout alone. A verified terminal provider failure reported for the order itself, or failure of the final allowed attempt (`AttemptNumber = 3`), moves the order to `Failed` per the state machine; a failure reported for one attempt only marks that attempt `Failed` while the order stays active for retry.
- Records correlated known-order contradictory evidence as `RequiresReview` with the matching `ReviewReasonCode`; unknown-order evidence appends an accepted `UnmatchedOrder` event/ack with null order/attempt and no order/room/notification mutation.
- Emits structured logs with `paymentOrderId`, `correlationId`, and provider event key; never logs secrets or PII.

### 9. Test matrix PAY-01..PAY-24

| ID | Layer | Scenario | Expected |
|---|---|---|---|
| PAY-01 | Domain | Create `PaymentOrder` and `PaymentAttempt` #1 with valid snapshot | Initial status `Created`, `Version = 1`, `AttemptCount = 1`, `AmountVnd = Rooms.DepositVnd`, `Currency = VND`, `ExpiresAtUtc = CreatedAtUtc + 15 min`, attempt `Initiated`, `ProviderOrderRef = RTR-{OrderId12}-A1`. |
| PAY-02 | Domain | Allowed and forbidden order/attempt state transitions, attempt failure vs order Failed | Allowed transitions succeed; forbidden ones (e.g. `Succeeded → Pending/Failed/Cancelled/Expired`, attempt `Succeeded → Failed`) throw/return invalid state and do not change history; `Initiated → Launched` when form served; `Initiated/Launched → Failed` on verified terminal provider failure for that attempt; one failed attempt marks only that attempt `Failed` and does NOT fail the order while attempts and time remain (`Created`/`Pending` stays active, hold continues, retry via `createPaymentAttempt`); final allowed attempt (`AttemptNumber = 3`) failure or verified order-level terminal failure DOES move the order to `Failed` (`FailedAtUtc` set, other non-terminal attempts `Expired`, hold released, no further attempts); timeout never marks attempt/order `Failed`; attempt `Succeeded` is terminal; launcher token TTL never expires an already-launched attempt while the order is active; verified success from `Created`/`Pending` matching `Initiated`/`Launched` attempt → `Succeeded`; order `Expired`/`Cancelled`/`Failed` moves non-terminal attempts to `Expired`; `RequiresReview` freezes attempts; `ConfirmSucceeded` requires `ReviewReasonCode != TransactionVoid`, marks matched attempt `Succeeded` (including from `Expired`/`Failed` on late/contradictory review) and other non-terminal attempts `Expired`; `ResolveOffline` leaves attempts unchanged; `TRANSACTION_VOID` keeps attempt `Succeeded`. |
| PAY-03 | Application | Client attempts to supply `amountVnd`, `currency`, `status`, or `payer` | Request whitelist rejects/ignores them; server snapshots `Rooms.DepositVnd` and JWT `sub`; amount tamper has no effect. |
| PAY-04 | Application | Same `Idempotency-Key` + same fingerprint replayed | Existing order returned `200` with `checkoutAction: null` (only `LaunchTokenHash` stored; raw launch URL never persisted or re-served); no new order/attempt/hold; a new launcher requires `createPaymentAttempt` and the old raw token cannot be reissued. |
| PAY-05 | Application | Same `Idempotency-Key` + different `roomId`/fingerprint | `409 PAYMENT_IDEMPOTENCY_CONFLICT`; original order untouched. |
| PAY-06 | Application/SQLite | Second student creates an order for a held room | `409 ROOM_DEPOSIT_IN_PROGRESS`; partial unique `UX_PaymentOrders_ActiveRoomHold` enforces one active order per room. |
| PAY-07 | Application/SQLite | Student with an active order creates another order for another room | `409 ACTIVE_PAYMENT_ORDER_EXISTS`; partial unique `UX_PaymentOrders_ActivePayerHold` enforces one active order per payer. |
| PAY-08 | Application/SQLite | 4th `createPaymentAttempt` on one order; duplicate `ProviderOrderRef` | 4th attempt → `409 PAYMENT_ATTEMPT_LIMIT_REACHED`; unique `(PaymentOrderId, AttemptNumber)` and `(Provider, ProviderOrderRef)` prevent collisions. |
| PAY-09 | API | Other user's order; anonymous; Landlord; locked account | `404 NOT_FOUND` (anti-IDOR); `401 UNAUTHORIZED`; `403 PAYMENT_NOT_ALLOWED`; `403 ACCOUNT_LOCKED` (student payment endpoints authorize via `PaymentPayerPolicy`, then use-case eligibility returns `PAYMENT_NOT_ALLOWED` instead of middleware `FORBIDDEN`). |
| PAY-10 | API/Infrastructure | IPN missing/wrong `X-Secret-Key` (including empty/malformed/snake_case bodies) | `401`; raw-body auth with `FixedTimeEquals` runs before parsing/model binding so no framework `400` pre-empts it; rejected event row `AuthenticationResult = Rejected`, `ProcessingStatus = RejectedAuth` and `PayloadSha256` without raw payload/headers; `ProviderEventKey` may be `NULL` when no parseable event id exists (partial unique dedupe applies only to `Accepted` rows); no payment/room change; comparison is fixed-time. |
| PAY-11 | Application/SQLite | Duplicate IPN and two concurrent IPNs for the same order | Duplicate → `200` ack `DuplicateIgnored`, no effect; concurrent → exactly one atomic `Succeeded` transition/room change/notification set via accepted event unique key + `BEGIN IMMEDIATE`. |
| PAY-12 | Integration | Authenticated IPN with amount or currency mismatch; unknown-order IPN | Mismatch on a known order → `RequiresReview` with `AmountMismatch`/`CurrencyMismatch`; never `Succeeded`; event `NeedsReview`; unknown order reference → accepted event with null order/attempt, `ProcessingStatus = UnmatchedOrder`, `NoteCode = UnmatchedReference`, `200` ack `received: true` with `paymentOrderId: null` and no order/room/notification mutation. |
| PAY-13 | Integration | Payment success arrives after room is no longer `Available` | `RequiresReview` with `RoomUnavailable`; room state unchanged; Admin resolves. |
| PAY-14 | Integration | Late payment arrives after `Expired`/`Cancelled`/`Failed` | `RequiresReview` with `LatePayment`; no silent success; evidence retained. |
| PAY-15 | Integration | `TRANSACTION_VOID` after `Succeeded` | `RequiresReview` with `TransactionVoid`; `SucceededAtUtc` and audit history retained; room remains `Rented`; attempt stays `Succeeded`; only `ResolveOffline` resolves it (manual refund outside system); `ConfirmSucceeded` is always rejected with `409 PAYMENT_INVALID_STATE` because `ReviewReasonCode = TransactionVoid` is excluded, even if the room later becomes `Available` through normal landlord/room moderation flow. |
| PAY-16 | Application | `cancelPaymentOrder` when provider is not `CAPTURED` vs already `CAPTURED`; missing/stale/weak `If-Match` | Not captured → `Cancelled` with `CancelledAtUtc` and non-terminal attempts `Expired`; captured/invalid state → `409 PAYMENT_INVALID_STATE`; `428 IF_MATCH_REQUIRED`/`412 ETAG_MISMATCH`/`409 CONCURRENCY_CONFLICT`. |
| PAY-17 | API/Application | Launch token generation, storage, expiry, and launcher headers | 256-bit base64url token (43 chars); raw launch URL returned once only in `201 createPaymentOrder` and `200 createPaymentAttempt` responses (`checkoutAction`), never stored or re-served; only SHA-256 `LaunchTokenHash` stored; `200` replay, `getMyPaymentOrder`, and `cancelPaymentOrder` return `checkoutAction: null`; new launcher requires `createPaymentAttempt` (old raw token cannot be reissued); TTL `min(5 min, ExpiresAtUtc)` expires only the launcher URL, not an already-launched attempt while order active; `Cache-Control: no-store`, `Referrer-Policy: no-referrer`, CSP `form-action`; invalid/expired → `404 PAYMENT_LAUNCH_TOKEN_INVALID` (`application/problem+json`) with the same no-store headers. |
| PAY-18 | Domain/Job | Order passes 15-minute expiry; provider returns 5xx/timeout during sweep | Order `Expired` with `ExpiredAtUtc`; when provider healthy, non-terminal attempts (`Initiated`/`Launched`) marked `Expired`; up to +5 min grace while provider unhealthy; timeout alone never marks `Failed`. |
| PAY-19 | Integration/Job | Dev Tunnel down when payment succeeds; reconciliation runs every 60 s | Provider order detail returns `CAPTURED`; reconciliation applies verified success atomically (`Succeeded`, matched attempt `Succeeded`, other non-terminal attempts `Expired`, room `Rented`, notifications). |
| PAY-20 | API/Application | Admin `resolvePaymentOrderReview` with `ConfirmSucceeded` | Allowed only when amount/currency match, `ReviewReasonCode != TransactionVoid`, room still `Available`, AND no other active (`Created`/`Pending`) `PaymentOrder` exists for the same `RoomId` (checked inside the same `BEGIN IMMEDIATE`; else `409 PAYMENT_INVALID_STATE`; `TransactionVoid` review is rejected even if room later `Available`); matched attempt `Succeeded` (including from `Expired`/`Failed` on late/contradictory review), other non-terminal attempts `Expired`; atomic success effect + notifications; `ReviewedByUserId`/`ReviewedAtUtc`/`ReviewResolutionNote`/`Version++`; `AuditLogs` post-commit; strong `If-Match`. |
| PAY-21 | API/Application | Admin `resolvePaymentOrderReview` with `ResolveOffline`; invalid actions/notes | Trimmed note 5–500 → `ResolvedOffline` (manual refund outside system), audit + `DepositReviewResolved` notification; bad note/action → `400 VALIDATION_FAILED`; invalid state → `409 PAYMENT_INVALID_STATE`. |
| PAY-22 | Application/Infrastructure | Verified success notifications and post-commit push | `DepositPaymentSucceeded` to Student and `RoomDepositReceived` to Landlord with `targetType = PaymentOrder`, rendered in recipient EN/VI (`PreferredLanguage`); FCM push best-effort post-commit (failure does not roll back payment). |
| PAY-23 | Security/Privacy | Inspect webhook rows, logs, receipts, and launch responses | No raw JSON body, headers, secrets, `card_number`, or `card_holder_name`; `PayloadSha256` only; logs contain correlation ids but no secrets/PII; `LandlordDepositReceiptDto` omits payer PII and provider internals. |
| PAY-24 | Contract/Docs | OpenAPI/ERD/BR parity, contract sync, and docs-only scope | Proposed OpenAPI has 12 unique operationIds, 10 ProblemCodes, exact enums/DTOs; ERD/ADR/BR-PAY-01..15 names match; runtime `docs/api/openapi.yaml` paths/components untouched; zero C#/XAML/SQL/test diffs. |

### 10. Consequences

- **Positive:** one server-authoritative payment model with explicit invariants; verified success atomically rents the room and notifies both parties; exceptions never lose money evidence; provider is isolated behind `IPaymentProviderPort`; T15.1 stays docs-only and CI-green; staged OpenAPI avoids contract drift and merge breakage.
- **Negative / trade-offs:** payment requires a live Dev Tunnel HTTPS URL during the demo for IPN; reconciliation adds up to ~60 s delay when IPN is missed; manual refunds are outside the system (ResolveOffline); sandbox credentials and merchant setup are required (shared team SePay Sandbox account, [business-analysis.md §10](../business-analysis.md)); the proposed OpenAPI lived separately until Chặng B, when it was promoted into `docs/api/openapi.yaml` in T15.2 and the proposed file was deleted.
- **Follow-up work (stages; no task IDs assigned):**
  - **Chặng A:** Domain `PaymentOrder` aggregate, `PaymentAttempt`, `PaymentWebhookEvent`, 5 payment enums, DTOs, ports, SQLite migration/repositories, `SepayPaymentGatewayAdapter`, `MockPaymentProviderAdapter`, use cases — without touching `ProblemCodes.All`, `Notification*` enums, `Client.Adapters`, or runtime `docs/api/openapi.yaml`.
  - **Chặng B (completed in T15.2):** Controllers, webhook, checkout launcher/return, `PaymentReconciliationService`, 3 ISP client gateways (HTTP + Mock), atomic OpenAPI promotion into `docs/api/openapi.yaml` (paths + complete components set) + delete proposed file, ProblemCodes/notification/enum/gateway sync test updates (including `HttpGatewayStubsTests`).
  - **Chặng C:** MAUI payment/status/receipt/admin-review pages and PageModels, EN/VI `.resx` strings, automation IDs, Appium/E2E journeys.
  - This ADR is **Accepted** as the architecture reference for `US15` (Online room deposit payment, `8 SP` on Google Sheet; language switch is tracked under `NFR-08`).
  - Remaining operational prerequisite before live demo: shared team SePay Payment Gateway Sandbox account ([business-analysis.md §10](../business-analysis.md)).

## Compliance

- **T15.1 (now):** no change to `docs/api/openapi.yaml` paths/components, so `ProblemCodesOpenApiSyncTests`, `ContractEnumsOpenApiSyncTests`, `ContractsOpenApiSyncTests`, `GatewayOperationMapTests`, `HttpGatewayStubsTests`, `CompareContractsAndMockTests`, `ArchitectureTests`, and `AutomationIdContractTests` remain green; zero C#/XAML/SQL/test/csproj/workflow changes.
- **Chặng B (completed in T15.2):** promotion was atomic — the proposed `paths` plus the complete proposed `components` set (`securitySchemes`, `headers`, `parameters`, `responses`, `schemas`) were merged into runtime `docs/api/openapi.yaml`, the proposed file was deleted, the 10 ProblemCodes were added to `ProblemCodes.All`, notification enum values were appended in exact 1..N order, the 5 payment Domain enums were registered in `ContractEnumsOpenApiSyncTests`, the 3 ISP client gateways were implemented, and sync tests were updated in the same PR.
- **Later stages:** `ArchitectureTests` must verify `PaymentOrder` exposes `ConcurrencyToken`, constructor/method invariants, fake/mock provider defaults off, and single-action use cases; the PAY-01..PAY-24 matrix must be implemented as layer-appropriate tests.
- **Approval:** registered as `Accepted` in [docs/adr/index.md](index.md).
