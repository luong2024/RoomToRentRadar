# ADR-015: Role-Aware AI Assistant Architecture (LLM Port, 2-Phase Confirmation & SQLite History)

- **Status:** Accepted
- **Date:** 2026-12-16
- **Story / Tasks:** US17 (T17.1–T17.5)

## Context

US17 adds a role-aware in-app AI Assistant for `Guest`, `Student`, `Landlord`, and `Admin` users that can search/summarize domain data, navigate MAUI screens, pre-fill filters/drafts, and execute mutating landlord status transitions (`Available`, `Rented`, `Unpublished`) with mandatory user confirmation (AC1–AC5).

Constraints from existing ADRs and team decisions:
- **ADR-001 / ADR-003:** Core (`Domain`, `Ports`, `Application`) must remain free of HTTP/LLM SDK dependencies; MAUI must never hold LLM secrets or bypass the API.
- **ADR-002:** SQLite is the single server datastore.
- **LLM flexibility:** The team will start with **Gemini API** (free tier) for demo/dev and later switch to a **local LLM (e.g., Qwen via Ollama/LM Studio/vLLM)** without rewriting business logic or UI.
- **Strict security:** LLM tool calls must never bypass server RBAC, ownership (anti-IDOR), optimistic concurrency (`If-Match`), or execute writes without explicit user confirmation.

## Decision

1. **Provider-agnostic Outbound Port (`IAiAssistantProviderPort`):**
   - Define `IAiAssistantProviderPort` in `RoomToRentRadar.Ports` with flat JSON tool schemas (`AiToolDefinition`) and normalized responses (`AiProviderResponse` with text or `AiToolCallRequest[]`).
   - Select provider via `AiAssistant:Provider` (`Mock` | `Gemini` | `OpenAiCompatible`).
   - Implement `MockAiAssistantProviderAdapter` in T17.1 (deterministic EN/VI for Development/tests; **fail-fast startup error if enabled outside Development**).
   - Implement `GeminiAiAssistantProviderAdapter` in T17.2 using plain `HttpClient` (no heavy third-party SDK NuGet).
   - Future local Qwen models plug in via `OpenAiCompatibleAiAssistantProviderAdapter` targeting `/v1/chat/completions`.

2. **Server-side RBAC Tool Registry & 4-Layer System Prompt:**
   - Server resolves `AiExecutionContext` (`UserId`, `EffectiveRole`, `IsVerifiedLandlord`, `Locale`) strictly from JWT `ClaimsPrincipal` (never from request body or LLM arguments).
   - `IAiToolRegistry` filters tools sent to the LLM by role and re-validates every tool call before dispatch (defense-in-depth; violations throw `AiToolForbiddenException` → `403 AI_TOOL_FORBIDDEN`).
   - `AiSystemPromptBuilder` builds a 4-layer English system prompt (Core + Role Scope + Tool/Anti-Injection Rules + Runtime Context) with explicit locale output (`vi-VN` / `en-US`) and wraps tool results via `AiToolOutputSanitizer` to mitigate indirect prompt injection.

3. **2-Phase Confirm-Before-Write & SQLite Persistence:**
   - Authenticated users (`Student`, `Landlord`, `Admin`) persist history and pending actions in SQLite (`AssistantConversations`, `AssistantMessages`, `AssistantPendingActions`; migration `0021` in T17.2). `Guest` sessions stay stateless/in-memory on the client.
   - Write tools (`change_listing_status`) never mutate during `POST /api/assistant/messages`; they validate ownership/state/ETag and store a single-use `AssistantPendingAction` (5-minute TTL). Execution happens only on `POST /api/assistant/actions/{actionId}/confirm`, which re-verifies ownership, role, expiry, and invokes the real Inbound UseCase with `If-Match`.
   - Landlord drafting (`draft_listing_info`, `draft_house_rules`) returns structured `ClientAction` payloads that pre-fill `ListingEditorPage` / `HouseRulesEditorPage` so the landlord adds required photos/pin and saves explicitly.
   - Admin tools are strictly read/summarize + navigate (AC4).

4. **Client Bridge & UI (`SCR-AI-01`):**
   - Persistent FAB above `BottomNavBarControl` opens a dedicated Shell page (`AppRoutes.Assistant`) rather than a bottom sheet, avoiding Android IME/scroll conflicts and integrating cleanly with `INavigationService`.
   - `IAiActionDispatcher` (pure C#) checks `NavigationPolicy.CanAccess` before routing and bridges to `ISearchCriteriaStore`, `ICompareTrayService`, and `IAssistantDraftStore`.

## Consequences

- **Positive:** Swapping Gemini ↔ Qwen local requires only a single Infrastructure adapter and config change; pending confirmation cards survive API restarts and stay synchronized with chat history; every write action preserves full domain invariants, ETag concurrency, and `AuditLogs`.
- **Trade-offs:** Adds 3 small SQLite tables (`0021_ai_assistant.sql`) and requires keeping tool JSON schemas flat so smaller local models (Qwen 7B/14B) call tools reliably.
