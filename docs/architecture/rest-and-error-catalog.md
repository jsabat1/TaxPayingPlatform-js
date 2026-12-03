# REST Resource Catalog, State Machine Transitions and Idempotency-Key Execution Architecture (`TaxPayingPlatform`)

## REST Resource Catalog, State Machine Transitions, Pagination and API Styles

### 1.1 Translating the Aggregate State Machine & CQRS Commands/Queries into REST Endpoints

| Microservice | HTTP Method & URI Path (`/api/v1/...`) | CQRS Command / Query | Required Initial State -> Target State of Aggregate | Success Code | Safe? (RFC 9110) | Idempotent? (By Definition / `Idempotency-Key`) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `ClientPaymentAndQrCode` | `POST /api/v1/tax-payment-instructions` | `CreateTaxPaymentInstructionCommand` | `[*]` -> `Pending` | `201 Created` (+ `Location: /api/v1/tax-payment-instructions/{instructionId}`) | No | Through `Idempotency-Key` |
| `ClientPaymentAndQrCode` | `GET /api/v1/tax-payment-instructions` | `GetTaxPaymentInstructionsPageQuery` *(extends `GetAllTaxPaymentInstructionsQuery` & `GetTaxPaymentInstructionsByClientIdQuery`)* | Any -> Unchanged *(Read-Only, `AsNoTracking`)* | `200 OK` | Yes | By definition (RFC 9110) |
| `ClientPaymentAndQrCode` | `GET /api/v1/tax-payment-instructions/{instructionId}` | `GetTaxPaymentInstructionByIdQuery` | Any -> Unchanged *(Read-Only, `AsNoTracking`)* | `200 OK` | Yes | By definition (RFC 9110) |
| `ClientPaymentAndQrCode` | `POST /api/v1/tax-payment-instructions/{instructionId}/qr-codes` | `GenerateBankingPaymentQrCodeCommand` | `Pending` *(or any non-`Paid` state on QR regeneration; forbidden in `Paid` per `INV-01`)* -> `QrCodeGenerated` | `200 OK` | No | Through `Idempotency-Key` |
| `ClientPaymentAndQrCode` | `PUT /api/v1/tax-payment-instructions/{instructionId}/qr-code-display` | `DisplayTaxPaymentQrCodeCommand` | `QrCodeGenerated` -> `QrCodeDisplayed` *(re-calling when already `QrCodeDisplayed` keeps state unchanged; requires generated QR)* | `204 No Content` | No | By definition (RFC 9110) |
| `ClientPaymentAndQrCode` | `POST /api/v1/tax-payment-instructions/{instructionId}/bank-transfers` | `InitiateBankTransferViaQrCodeCommand` | `QrCodeGenerated` / `QrCodeDisplayed` / `TransferInitiated` *(before `PaymentDeadline`, not `Overdue` per `INV-02`)* -> `TransferInitiated` | `200 OK` | No | Through `Idempotency-Key` |
| `ClientPaymentAndQrCode` | `POST /api/v1/tax-payment-instructions/{instructionId}/payment-confirmations` | `ConfirmTaxPaymentCompletionCommand` | `TransferInitiated` *(or `QrCodeGenerated` / `QrCodeDisplayed` with valid receipt >= 5 chars before deadline; forbidden in `Paid` / `Overdue` per `INV-02`, `INV-03`)* -> `Paid` | `200 OK` | No | Through `Idempotency-Key` |
| `ClientPaymentAndQrCode` | `POST /api/v1/tax-payment-instructions/{instructionId}/overdue-markings` | `MarkTaxObligationAsOverdueCommand` | `Pending` / `QrCodeGenerated` / `QrCodeDisplayed` / `TransferInitiated` *(`currentTime > PaymentDeadline`; forbidden in `Paid` per `INV-05`)* -> `Overdue` | `200 OK` | No | Through `Idempotency-Key` |
| `ClientPaymentAndQrCode` | `DELETE /api/v1/tax-payment-instructions/{instructionId}` | `DeleteTaxPaymentInstructionCommand` | `Pending` / `QrCodeGenerated` / `QrCodeDisplayed` / `Overdue` *(forbidden in `Paid` or `TransferInitiated` per `INV-06`)* -> `[Deleted]` | `204 No Content` | No | By definition (RFC 9110 — repeated `DELETE` returning `404` leaves server state identically absent) |
| `TaxObligationManagement` *(Upstream `[U]`)* | `POST /api/v1/monthly-tax-settlements/{settlementId}/approvals` | `ApproveMonthlyTaxSettlementCommand` | `Draft` -> `Approved` *(publishes `MonthlyTaxSettlementApproved` / triggers async `ClientPaymentAndQrCode` instruction sync)* | `202 Accepted` (+ `Location: /api/v1/monthly-tax-settlements/{settlementId}`) | No | Through `Idempotency-Key` |
| `MultichannelNotification` *(Downstream `[D]`)* | `POST /api/v1/tax-notifications/payment-reminders` | `ScheduleTaxPaymentReminderCommand` | `[*]` -> `Queued` *(async dispatch via external Email/SMS/Push gateways with `Primary` -> `Fallback` failover)* | `202 Accepted` (+ `Location: /api/v1/tax-notifications/{notificationId}`) | No | Through `Idempotency-Key` |
| `MultichannelNotification` *(Downstream `[D]`)* | `PUT /api/v1/clients/{clientId}/notification-preferences` | `UpdateNotificationPreferencesCommand` | `Configured` -> `Configured` *(enforces `NotificationPreferences`: `Primary != Fallback`)* | `204 No Content` | No | By definition (RFC 9110) |

#### Conscious Choice of `2xx` Status Codes
- **`201 Created` (+ `Location` header):** Used for synchronous creation of a new aggregate root (`POST /api/v1/tax-payment-instructions`) where the server assigns `TaxPaymentInstructionId` and returns the canonical URI in `Location`.
- **`200 OK`:** Used for synchronous read queries (`GET`) and synchronous state-machine transitions (`POST .../qr-codes`, `.../bank-transfers`, `.../payment-confirmations`, `.../overdue-markings`) that immediately return the updated `TaxPaymentInstructionDto` representation.
- **`202 Accepted` (+ `Location` header):** Used for asynchronous cross-boundary workflows (`POST .../approvals` triggering `MonthlyTaxSettlementApproved` / Store & Forward sync, and `POST .../payment-reminders` queueing external Email/SMS/Push delivery) so callers do not block on downstream network latencies.
- **`204 No Content`:** Used for naturally idempotent full-state replacement (`PUT .../qr-code-display`, `PUT .../notification-preferences`) and guarded deletion (`DELETE /api/v1/tax-payment-instructions/{instructionId}`) where no response payload is needed.

#### RMM Level 3 (HATEOAS) State-Driven Controls for Taxpayer Portal UI
For inter-service communication (`TaxObligationManagement` / `MultichannelNotification`), **RMM Level 2** is the required baseline (`openapi-client-payment.yaml`). At the **Taxpayer Portal** boundary (`GET /api/v1/tax-payment-instructions/{instructionId}`), responses may include `_links` computed directly from `TaxPaymentInstruction.Status` so the frontend never duplicates `INV-01`..`INV-06` rules:

- When `status == "QrCodeDisplayed"` (before `paymentDeadline`): `_links` exposes `self`, `initiate-transfer` (`POST .../bank-transfers`), `confirm-payment` (`POST .../payment-confirmations`), and `delete` (`DELETE ...`).
- When `status == "Paid"`: `generate-qr`, `initiate-transfer`, `confirm-payment`, `mark-overdue`, and `delete` **disappear** from `_links`, leaving only `self` (reflecting `INV-01`, `INV-05`, and `INV-06` directly from the Domain layer).

---

### 1.2 Collection Query, Keyset/Cursor Pagination & JSON Envelope Design

**Target Endpoint:** `GET /api/v1/tax-payment-instructions` (`ClientPaymentAndQrCode`, `AsNoTracking` read path).


#### Allowed Query Parameters & Constraints

| Parameter | Type | Default | Constraints / Allowed Values | Purpose |
| :--- | :--- | :--- | :--- | :--- |
| `cursor` | `string` (opaque Base64URL) | `null` (first page) | Issued exclusively by previous response's `nextCursor` | Keyset continuation token encoding `(sortValue, instructionId)` |
| `pageSize` | `integer` | `20` | `1 <= pageSize <= 50` (**`maxPageSize = 50 <= 100`**); values `> 50` or `< 1` return `400 Bad Request` | Bounds memory and payload size per page |
| `clientId` | `string` (`uuid`) | `null` | Valid UUID | Filters obligations for a specific taxpayer (`ClientId`) |
| `status` | `string` (enum) | `null` | `Pending`, `QrCodeGenerated`, `QrCodeDisplayed`, `TransferInitiated`, `Paid`, `Overdue` | Filters by current `TaxPaymentStatus` |
| `taxAuthorityCode` | `string` | `null` | Pattern `^[A-Z0-9-]{2,16}$` (e.g., `US-VAT7`, `US-PIT5`, `ZUS-DRA`) | Filters by Polish tax authority / form target |
| `deadlineFrom` / `deadlineTo` | `string` (`date-time` UTC) | `null` | ISO-8601 UTC timestamps (`deadlineFrom <= deadlineTo`) | Filters instructions within a statutory deadline window (used by `MultichannelNotification` reminder scans) |
| `sortBy` | `string` (enum) | `paymentDeadline` | `paymentDeadline`, `obligationAmount` | Primary sort field (always paired with tie-breaker `instructionId ASC`) |
| `sortDirection` | `string` (enum) | `asc` | `asc`, `desc` | Sort order (`asc` surfaces urgent upcoming deadlines first) |

#### Example Request & JSON Response Envelope

```http
GET /api/v1/tax-payment-instructions?clientId=3fa85f64-5717-4562-b3fc-2c963f66afa6&status=QrCodeGenerated&sortBy=paymentDeadline&sortDirection=asc&pageSize=2 HTTP/1.1
Host: taxpaying-client-payment-api:8080
Accept: application/json
```

```json
{
  "items": [
    {
      "instructionId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
      "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "monthlyTaxSettlementId": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
      "obligationAmount": 1450.75,
      "currency": "PLN",
      "microAccountNumber": "12345678901234567890123456",
      "taxAuthorityCode": "US-VAT7",
      "paymentDeadline": "2026-12-25T23:59:59Z",
      "status": "QrCodeGenerated",
      "isQrCodeDisplayed": false,
      "encodedQrCode": {
        "microAccountNumber": "12345678901234567890123456",
        "amount": 1450.75,
        "currency": "PLN",
        "taxAuthorityCode": "US-VAT7",
        "payload": "||PL|12345678901234567890123456|145075|US-VAT7|||",
        "generatedAt": "2026-12-01T10:15:00Z"
      },
      "transferAttempts": [],
      "paymentReceiptReference": null,
      "confirmedAt": null
    },
    {
      "instructionId": "a2b3c4d5-e6f7-4890-ab12-cd34ef567890",
      "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "monthlyTaxSettlementId": "1f2e3d4c-5b6a-4789-8012-3456789abcde",
      "obligationAmount": 1600.32,
      "currency": "PLN",
      "microAccountNumber": "12345678901234567890123456",
      "taxAuthorityCode": "ZUS-DRA",
      "paymentDeadline": "2026-12-20T23:59:59Z",
      "status": "QrCodeGenerated",
      "isQrCodeDisplayed": false,
      "encodedQrCode": {
        "microAccountNumber": "12345678901234567890123456",
        "amount": 1600.32,
        "currency": "PLN",
        "taxAuthorityCode": "ZUS-DRA",
        "payload": "||PL|12345678901234567890123456|160032|ZUS-DRA|||",
        "generatedAt": "2026-12-01T10:16:00Z"
      },
      "transferAttempts": [],
      "paymentReceiptReference": null,
      "confirmedAt": null
    }
  ],
  "pageSize": 2,
  "hasNextPage": true,
  "nextCursor": "eyJkZWFkbGluZSI6IjIwMjYtMTItMjVUMjM6NTk6NTlaIiwiaWQiOiI3YzllNjY3OS03NDI1LTQwZGUtOTQ0Yi1lMDdmYzFmOTBhZTcifQ"
}
```

---

### 1.3 API Style Trade-Off Analysis: REST vs. gRPC vs. GraphQL in `TaxPayingPlatform`

| API Style | Primary Strength | Where It Fits in `TaxPayingPlatform` | Why Chosen or Deferred |
| :--- | :--- | :--- | :--- |
| **REST + OpenAPI 3.1.0 (RMM Level 2/3)** | Uniform HTTP semantics, built-in caching, RFC 9457 `ProblemDetails`, `Idempotency-Key`, Tolerant Reader JSON evolution, universal tooling | **Baseline for all external/public APIs and standard microservice contracts** (`ClientPaymentAndQrCode`, `TaxObligationManagement`, `MultichannelNotification`) | Best fit for modeling the `TaxPaymentInstruction` aggregate state machine, clear HTTP error/retry semantics (`resilience-policies.md`), and zero-coupling contract governance (`FF-06`). |
| **gRPC (HTTP/2 + Protobuf)** | Strongly-typed binary serialization, low latency, low CPU/bandwidth overhead, native server/bidirectional streaming | **Candidate for high-throughput internal east-west calls:**<br>1. `TaxObligationManagement -> ClientPaymentAndQrCode` bulk batch-creation stream when accountants approve thousands of monthly VAT/PIT/ZUS settlements simultaneously before the 20th/25th deadline.<br>2. `MultichannelNotification -> ClientPaymentAndQrCode` server-streaming feed of approaching-deadline / overdue instructions for the scheduled reminder worker. | Not needed for low-volume CRUD or browser-facing calls (requires gRPC-Web proxy and loses human-readable HTTP semantics), but becomes strongly justified if monthly deadline spikes exceed REST/JSON serialization budgets or require streaming backpressure. |
| **GraphQL** | Client-driven flexible projection over a unified graph, eliminating N+1 HTTP waterfalls and over-fetching on mobile clients | **Candidate for a Frontend BFF (Backend-for-Frontend) Gateway** serving the **Accountant & Taxpayer Dashboard** (fetching a taxpayer's `MonthlyTaxSettlement` from `TaxObligationManagement`, active `TaxPaymentInstruction` + QR/attempts from `ClientPaymentAndQrCode`, and recent `TaxNotification` delivery logs from `MultichannelNotification` in a single request). | **Not** used for inter-microservice commands or state transitions (loses HTTP status semantics, complicates `Idempotency-Key` and Polly retry classification, and risks coupling bounded contexts). Strictly suited to read-heavy UI aggregation behind an API Gateway/BFF. |

---

## Stage 2: Server-Side & Client-Side Execution Architecture of `Idempotency-Key`

### 2.1 Protected Critical Operation

- **Primary Walkthrough Operation:** `POST /api/v1/tax-payment-instructions` (`CreateTaxPaymentInstructionCommand` in `TaxPayingPlatform.ClientPaymentAndQrCode`).
- **Why this operation is critical:** It is invoked synchronously across the network by `TaxObligationManagement` (`HttpClientPaymentInstructionAdapter`) whenever a monthly VAT/PIT/ZUS settlement is approved, as well as by the portal API. If the HTTP `201 Created` response is lost due to a transient network drop and Polly retries the `POST`, executing it twice without server-side idempotency would create **duplicate `TaxPaymentInstruction` rows** for the same `MonthlyTaxSettlementId`, violating `FF-07` (`0` duplicates) and risking double tax payments by the taxpayer.
- **Uniform Coverage:** The exact same `IdempotencyFilter` / middleware and `client_payment.IdempotentRequests` table protect **all** `POST` intention endpoints in `ClientPaymentAndQrCode` (`/api/v1/tax-payment-instructions`, `.../qr-codes`, `.../bank-transfers`, `.../payment-confirmations`, `.../overdue-markings`).

---

### 2.2 Server-Side Execution Sequence Diagram (All 4 Paths)

```mermaid
sequenceDiagram
    participant Client as Caller: TaxObligationManagement<br/>(HttpClientPaymentInstructionAdapter)
    participant Filter as IdempotencyFilter / Middleware<br/>(ClientPaymentAndQrCode.Presentation)
    participant DB as SQL Server Schema: client_payment.*<br/>(IdempotentRequests + TaxPaymentInstructions)
    participant Handler as CreateTaxPaymentInstructionCommandHandler<br/>(ClientPaymentAndQrCode.Application)

    Client->>Filter: POST /api/v1/tax-payment-instructions<br/>Header: Idempotency-Key = K1<br/>Body: JSON (obligationAmount: 1450.75 PLN, US-VAT7)

    Note over Filter: Validates Idempotency-Key is a valid UUID.<br/>Computes SHA-256 hash of canonical JSON body -> HashA.

    Filter->>DB: SELECT Status, RequestPayloadHash, ResponseStatusCode, ResponseBodyJson, ResponseLocation<br/>FROM client_payment.IdempotentRequests<br/>WHERE IdempotencyKey = K1 AND RequestPath = '/api/v1/tax-payment-instructions'

    alt Path 1: Record DOES NOT EXIST (First call with key K1)
        Filter->>DB: INSERT client_payment.IdempotentRequests<br/>(IdempotencyKey = K1, RequestPath, RequestPayloadHash = HashA,<br/>Status = 'InProgress', CreatedAtUtc, ExpiresAtUtc = +24h)
        Note right of DB: Composite PK (IdempotencyKey, RequestPath) atomically<br/>blocks racing duplicates at DB level (SQL error 2627/2601 -> Path 3).
        Filter->>Handler: HandleAsync(CreateTaxPaymentInstructionCommand, ct)
        Handler->>DB: Atomic COMMIT in ONE local SQL transaction (SaveChangesAsync):<br/>1. INSERT client_payment.TaxPaymentInstructions (Status = 'Pending')<br/>2. UPDATE client_payment.IdempotentRequests<br/>   SET Status = 'Completed', ResponseStatusCode = 201,<br/>       ResponseLocation = '/api/v1/tax-payment-instructions/{id}',<br/>       ResponseBodyJson = ResultJson
        DB-->>Handler: Transaction committed
        Handler-->>Filter: TaxPaymentInstructionDto (201 Created)
        Filter-->>Client: HTTP 201 Created<br/>Location: /api/v1/tax-payment-instructions/{id}<br/>Body: ResultJson

    else Path 2: Record EXISTS, Status == 'Completed' AND RequestPayloadHash == HashA (Safe retry)
        Note over Filter,Handler: Command Handler and Domain aggregate ARE NOT CALLED!
        Filter-->>Client: HTTP 201 Created (saved ResponseStatusCode)<br/>Location: saved ResponseLocation<br/>Header: Idempotent-Replayed: true<br/>Body: saved ResponseBodyJson

    else Path 3: Record EXISTS, Status == 'InProgress' (Parallel race of two concurrent requests)
        Note over Filter,Handler: First request with key K1 has not committed yet.<br/>Command Handler IS NOT CALLED!
        Filter-->>Client: HTTP 409 Conflict (application/problem+json)<br/>Header: Retry-After: 2<br/>errorCode: "idempotency.request_in_progress"

    else Path 4: Record EXISTS, RequestPayloadHash != HashA (Parameter swap, e.g. amount changed to 2500.00 PLN)
        Note over Filter,Handler: Key K1 was reused with a different request payload.<br/>Command Handler IS NOT CALLED!
        Filter-->>Client: HTTP 422 Unprocessable Entity (application/problem+json)<br/>errorCode: "idempotency.payload_mismatch"
    end
```

---

### 2.3 `client_payment.IdempotentRequests` Data Model & Transactional Atomicity

#### Architectural Placement & Fitness Function Compliance
- **Same Database Schema (`client_payment.*`):** `client_payment.IdempotentRequests` resides in the exact same SQL Server database and schema managed by `ClientPaymentDbContext` as `client_payment.TaxPaymentInstructions` and `client_payment.BankTransferAttempts`.
- **Single Local ACID Transaction (No Split-Brain):** Because the aggregate write (`TaxPaymentInstructions`) and the idempotency record completion (`IdempotentRequests.Status = 'Completed'`) execute inside the same EF Core `DbContext` transaction (`SaveChangesAsync`), a pod crash can never leave a committed `TaxPaymentInstruction` without its corresponding `Completed` idempotency record (avoiding the dual-write hazard of an external Redis cache).
- **Clean Architecture & `FF-01` / `FF-04` / `FF-05` Compliance:** The `IdempotentRequest` persistence entity and `IdempotentRequestConfiguration` are `internal sealed` inside `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure/Persistence/`. Zero HTTP/idempotency tables or types enter `.Domain` (`FF-01`), and zero foreign keys cross into `tax_obligation.*` or `multichannel_notification.*` (`FF-05`).

#### Table Schema Specification: `client_payment.IdempotentRequests`

| Column Name | SQL Server Data Type | Nullability / Constraints | Description |
| :--- | :--- | :--- | :--- |
| `IdempotencyKey` | `uniqueidentifier` | `NOT NULL`, **Composite PK (1/2)** | UUID received from the `Idempotency-Key` HTTP header |
| `RequestPath` | `nvarchar(200)` | `NOT NULL`, **Composite PK (2/2)** | Normalized HTTP route path (e.g., `/api/v1/tax-payment-instructions`) |
| `RequestPayloadHash` | `char(64)` | `NOT NULL` | Lowercase hex SHA-256 hash of the canonicalized JSON request body (for bodyless `POST` such as `/qr-codes`, hashes the empty payload `e3b0c442...`) |
| `Status` | `nvarchar(20)` | `NOT NULL`, `CHECK (Status IN ('InProgress', 'Completed'))` | Lifecycle lock state of the idempotent execution |
| `ResponseStatusCode` | `int` | `NULL` *(populated on `Completed`)* | Original HTTP status code (`201`, `200`, etc.) to replay verbatim |
| `ResponseLocation` | `nvarchar(300)` | `NULL` *(populated for `201`/`202`)* | Original `Location` header URI replayed on `201 Created` retries |
| `ResponseBodyJson` | `nvarchar(max)` | `NULL` *(populated on `Completed`)* | Exact serialized JSON response body returned on first execution |
| `CreatedAtUtc` | `datetime2(7)` | `NOT NULL` | UTC timestamp when the key was first accepted |
| `ExpiresAtUtc` | `datetime2(7)` | `NOT NULL` | Expiration timestamp (**TTL = 24 hours** by default: `CreatedAtUtc + 24h`) |

- **Primary Key:** `PK_IdempotentRequests` on `(IdempotencyKey, RequestPath)` — enforces atomic uniqueness across concurrent pods.
- **Secondary Index (TTL Purge):** `IX_IdempotentRequests_ExpiresAtUtc` on `(ExpiresAtUtc)` — enables a scheduled background cleanup job to delete expired keys (`WHERE ExpiresAtUtc < SYSUTCDATETIME()`) without locking active payment writes.
- **Failure Handling (Unhandled Exceptions / Rollback):** If the domain command throws a deterministic `4xx` domain exception (`QrCodeGenerationFailedException`, `TaxPaymentDeadlineExpiredException`, `PaymentVerificationFailedException`) or an unhandled `5xx` error occurs before commit, the `InProgress` lock row is deleted (or rolled back) so the key does not remain permanently stuck in `InProgress` (with a safety lease timeout fallback if a pod crashes mid-flight).

#### Entity-Relationship Diagram (Same Schema, Same Local SQL Transaction)

```mermaid
erDiagram
    IDEMPOTENT_REQUESTS {
        uniqueidentifier IdempotencyKey PK "UUID from Idempotency-Key HTTP header"
        nvarchar(200) RequestPath PK "e.g. /api/v1/tax-payment-instructions"
        char(64) RequestPayloadHash "SHA-256 hex digest of JSON request body"
        nvarchar(20) Status "InProgress | Completed"
        int ResponseStatusCode "HTTP status (201/200; NULL when InProgress)"
        nvarchar(300) ResponseLocation "Saved Location header for 201 replays"
        nvarchar(max) ResponseBodyJson "Serialized JSON response payload"
        datetime2 CreatedAtUtc "UTC acceptance timestamp"
        datetime2 ExpiresAtUtc "TTL expiration (CreatedAtUtc + 24h)"
    }

    TAX_PAYMENT_INSTRUCTIONS {
        uniqueidentifier Id PK "TaxPaymentInstructionId"
        uniqueidentifier ClientId "Taxpayer ClientId"
        uniqueidentifier MonthlyTaxSettlementId "Reference by ID to TaxObligationManagement"
        decimal(18_2) ObligationAmount "TaxAmount.Value (> 0)"
        char(3) Currency "ISO-4217 code (e.g. PLN)"
        nvarchar(26) MicroAccountNumber "26-digit Polish tax micro-account"
        nvarchar(16) TaxAuthorityCode "e.g. US-VAT7, US-PIT5, ZUS-DRA"
        datetimeoffset PaymentDeadline "Statutory UTC deadline"
        nvarchar(32) Status "Pending | QrCodeGenerated | QrCodeDisplayed | TransferInitiated | Paid | Overdue"
        bit IsQrCodeDisplayed "True after DisplayTaxPaymentQrCode"
        nvarchar(100) PaymentReceiptReference "ZUS/US receipt (>= 5 chars, NULL until Paid)"
        datetimeoffset ConfirmedAt "UTC confirmation timestamp (NULL until Paid)"
    }

    IDEMPOTENT_REQUESTS ||--o| TAX_PAYMENT_INSTRUCTIONS : "committed atomically in one client_payment SQL transaction"
```

---

### 2.4 Client-Side `Idempotency-Key` Generation Rule (Normative Rule for AI Agents & `AGENTS.md`)

> **Rule (Client-Side Idempotency-Key Lifecycle):**  
> In every calling service (`TaxObligationManagement` calling `ClientPaymentAndQrCode`, `ClientPaymentAndQrCode` calling the external Polish Mobile Banking Gateway via `IPolishBankingQrGatewayPort`, or the Taxpayer Portal frontend), the `Idempotency-Key` MUST be **created once or derived deterministically from the business intent BEFORE entering any HTTP Resilience / Polly Retry pipeline**.  
> **NEVER** call `Guid.NewGuid()` inside an `HttpClient` adapter method, `DelegatingHandler`, or retry callback.

#### Why Generating `Guid.NewGuid()` Inside a Retry Loop Breaks Idempotency
In `docs/architecture/resilience-policies.md`, `HttpClientPaymentInstructionAdapter` (`TaxObligationManagement -> ClientPaymentAndQrCode`) executes up to **3 attempts** (1 initial + 2 retries on `502`/`503`/`504`/`Timeout`), and `PolishBankingHttpAdapter` executes up to **4 attempts** (1 initial + 3 retries). If `Guid.NewGuid()` is invoked inside the retried method, Attempt #1 sends `K1`, Attempt #2 sends `K2`, and Attempt #3 sends `K3`. The receiving server sees three brand-new keys (Path 1 every time) and creates duplicate payment instructions or duplicate banking QR registrations.

#### Anti-Pattern vs. Target Pattern (C# / `TaxPayingPlatform`)

```csharp
// FORBIDDEN ANTI-PATTERN: generates a new Idempotency-Key on every Polly retry!
internal sealed class BrokenHttpClientPaymentInstructionAdapter
{
    private readonly HttpClient _httpClient;

    public async Task<PaymentInstructionCreatedDto> CreateInstructionAsync(
        CreateTaxPaymentInstructionRequest request,
        CancellationToken ct)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tax-payment-instructions");
        // BUG: Every retry attempt generates a DIFFERENT Guid -> Path 1 runs multiple times -> duplicate instructions!
        httpRequest.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        httpRequest.Content = JsonContent.Create(request);

        var response = await _httpClient.SendAsync(httpRequest, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PaymentInstructionCreatedDto>(cancellationToken: ct))!;
    }
}
```

```csharp
// TARGET PATTERN: IdempotencyKey is bound to the business intent BEFORE the Polly Retry pipeline.
// Example: TaxObligationManagement passes a deterministic or persisted key (e.g., derived from MonthlyTaxSettlementId)
// through the outbound port contract; every retry sends the EXACT SAME Idempotency-Key header.
internal sealed class HttpClientPaymentInstructionAdapter : IClientPaymentInstructionPort
{
    private readonly HttpClient _httpClient; // Configured with Polly Retry + CircuitBreaker + Timeout

    public async Task<PaymentInstructionCreatedDto> CreateInstructionAsync(
        CreateTaxPaymentInstructionRequest request,
        Guid idempotencyKey, // Created once in Application command / deterministically bound to MonthlyTaxSettlementId
        CancellationToken ct)
    {
        if (idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("IdempotencyKey must be provided before entering the HTTP retry pipeline.", nameof(idempotencyKey));
        }

        // HttpRequestMessage is recreated per retry attempt inside the resilience handler,
        // but ALWAYS reuses the identical fixed idempotencyKey parameter.
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tax-payment-instructions");
        httpRequest.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
        httpRequest.Content = JsonContent.Create(request);

        var response = await _httpClient.SendAsync(httpRequest, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PaymentInstructionCreatedDto>(cancellationToken: ct))!;
    }
}
```