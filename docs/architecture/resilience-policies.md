**Primary synchronous write call modeled in diagrams**

* **Calling Service & Handler:** `TaxPayingPlatform.ClientPaymentAndQrCode` (`GenerateBankingPaymentQrCodeCommandHandler`, invoked by `POST /api/v1/tax-payment-instructions/{instructionId}/qr-codes` with header `Idempotency-Key`)
* **Outgoing Port (`.Application/Ports`):** `IPolishBankingQrGatewayPort` (`RegisterQrPaymentInstructionAsync(TaxPaymentInstruction instruction, Guid idempotencyKey, CancellationToken cancellationToken)`)
* **ACL & HTTP Adapter (`internal sealed` in `.Infrastructure/Acl`, guarded by `FF-04`):** `PolishBankingQrAcl` -> `PolishBankingModelTranslator` (`CultureInfo.InvariantCulture`) -> `PolishBankingHttpAdapter`
* **Target External Upstream (`[External U]`):** `Polish Mobile Banking Application (Legacy Bank QR Gateway)` — `POST /api/legacy/zlecenie-qr` (`PRZELEW_QR_REQ_DTO` + `Idempotency-Key`)
* **Fallback Strategy:** **Controlled Fail Fast** — throws `BankingGatewayIntegrationException`, translated at `TaxPaymentInstructionsController` into `HTTP 503 Service Unavailable`, header `Retry-After: 15`, and RFC 9457 `application/problem+json` with `errorCode: "banking_gateway.unavailable"` (per `docs/contracts/openapi-client-payment.yaml` and `FF-06` / `FF-07`).

---

### Diagram 1: 5-Layer Resilience Pipeline (`ClientPaymentAndQrCode -> Polish Mobile Banking Gateway`)

### Two-Level Timeout Budget Verification

$$\text{TotalRequestTimeout} > (N_{\text{retries}} + 1) \times \text{AttemptTimeout} + \sum_{k=1}^{N_{\text{retries}}} t_{\text{backoff},\max}(k)$$

* `AttemptTimeout` = `2.0 s`
* `MaxRetryAttempts` = `3` (maximum `3 + 1 = 4` tries -> `4 × 2.0 s = 8.0 s`)
* `BackoffType` = `Exponential`, `BaseDelay` = `1.0 s`, `UseJitter` = `true` (maximum backoff windows: `1.0 s + 2.0 s + 4.0 s = 7.0 s`)
* Worst-case cumulative duration: `8.0 s + 7.0 s = 15.0 s`
* **`TotalRequestTimeout` = `16.0 s`** (`16.0 s > 15.0 s` — valid budget; outer timer never preempts inner retries)

```mermaid
flowchart LR
    CALLER["GenerateBankingPaymentQrCodeCommandHandler<br/>(TaxPayingPlatform.ClientPaymentAndQrCode.Application)<br/>Receives fixed Idempotency-Key = K1<br/>and CancellationToken ct BEFORE calling port"]

    subgraph PIPELINE["5-Layer Resilience Pipeline: PolishBankingHttpAdapter (IPolishBankingQrGatewayPort / PolishBankingQrAcl)"]
        direction LR
        L1["1. Fallback / Error Translation<br/>Catches BrokenCircuitException,<br/>TimeoutRejectedException, Bulkhead rejection,<br/>or final 5xx -> throws<br/>BankingGatewayIntegrationException<br/>(Controller: HTTP 503 + Retry-After: 15<br/>errorCode: banking_gateway.unavailable)"]
        L2["2. TotalRequestTimeout<br/>Total budget: 16.0 s<br/>(16.0 s > 4 x 2.0 s + 7.0 s = 15.0 s)<br/>HttpClient.Timeout = InfiniteTimeSpan"]
        L3["3. Retry (Backoff + Jitter)<br/>MaxRetryAttempts = 3<br/>Exponential: BaseDelay = 1.0 s, UseJitter = true<br/>Reuses SAME Idempotency-Key = K1<br/>ShouldHandle (RETRY): 502, 503, 504,<br/>408, 429 (Retry-After), Timeout, Network<br/>NO RETRY (0 ms pass-through):<br/>BrokenCircuitException, 400 (payment_instruction.validation_failed),<br/>401, 403, 404 (payment_instruction.not_found),<br/>409 (payment_instruction.idempotency_conflict),<br/>422 &amp; KOD_BL -11/-22/-33<br/>(qr_code_generation_failed, deadline_expired,<br/>verification_failed)"]
        L4["4. Circuit Breaker + Bulkhead<br/>Circuit Breaker (transient faults only):<br/>FailureRatio >= 50% in 30 s,<br/>MinimumThroughput = 10,<br/>BreakDuration = 15 s (OPEN -> 0 ms)<br/>Bulkhead (Concurrency Limiter):<br/>PermitLimit = 30 parallel / QueueLimit = 15"]
        L5["5. AttemptTimeout<br/>1 try limit: 2.0 s<br/>Cancels per-attempt CancellationToken<br/>for hanging TCP socket<br/>(+1 failure in CB, triggers Retry)"]

        L1 --> L2 --> L3 --> L4 --> L5
    end

    TARGET["Polish Mobile Banking Application<br/>(Legacy Bank QR Gateway)<br/>POST /api/legacy/zlecenie-qr<br/>Body: PRZELEW_QR_REQ_DTO<br/>Header: Idempotency-Key: K1"]

    CALLER -->|"RegisterQrPaymentInstructionAsync(instruction, K1, ct)"| L1
    L5 -->|"HTTP POST (same K1 on every try)"| TARGET

    style L1 fill:#d9ead3,stroke:#38761d,color:#111111
    style L2 fill:#cfe2f3,stroke:#1155cc,color:#111111
    style L3 fill:#fff2cc,stroke:#bf9000,color:#111111
    style L4 fill:#fce5cd,stroke:#b45f06,color:#111111
    style L5 fill:#d9d2e9,stroke:#674ea7,color:#111111
    style CALLER fill:#f3f3f3,stroke:#666666,color:#111111
    style TARGET fill:#f3f3f3,stroke:#666666,color:#111111
```

---

### Diagram 2: Outage Flow, Circuit Breaker (Closed -> Open -> Half-Open) and Controlled Fail Fast Fallback

```mermaid
sequenceDiagram
    actor Client as Taxpayer / API Consumer
    participant Handler as ClientPaymentAndQrCode<br/>(Handler + Layer 1 Fallback)
    participant Retry as Layer 3: Retry<br/>(Max = 3, Backoff + Jitter)
    participant CB as Layer 4: Circuit Breaker<br/>(50% / 30 s, Min = 10, Break = 15 s)
    participant Bank as Polish Mobile Banking Gateway<br/>(POST /api/legacy/zlecenie-qr)

    Note over Client,Bank: PHASE 1 - CLOSED: Banking gateway starts returning HTTP 503 / timing out at AttemptTimeout (2.0 s)

    Client->>Handler: POST /api/v1/tax-payment-instructions/{id1}/qr-codes (Idempotency-Key: K1)
    Handler->>Retry: RegisterQrPaymentInstructionAsync(instruction1, idempotencyKey = K1, ct)

    Retry->>CB: Try #1 (Key = K1)
    CB->>Bank: POST /api/legacy/zlecenie-qr (PRZELEW_QR_REQ_DTO, Idempotency-Key: K1)
    Bank-->>CB: HTTP 503 Service Unavailable (or AttemptTimeout 2.0 s)
    CB-->>Retry: 503 / TimeoutRejectedException (Try #1 failed)

    Note over Retry: ShouldHandle(503 / Timeout) == TRUE -> Exponential Backoff + Jitter (~1.0 s), keeps Key = K1

    Retry->>CB: Try #2 (SAME Idempotency-Key = K1)
    CB->>Bank: POST /api/legacy/zlecenie-qr (PRZELEW_QR_REQ_DTO, Idempotency-Key: K1)
    Bank-->>CB: HTTP 503 Service Unavailable (or AttemptTimeout 2.0 s)
    Note over CB: 30 s rolling window: calls >= 10 (MinimumThroughput)<br/>AND failure rate >= 50% -> CLOSED -> OPEN (BreakDuration = 15 s)
    CB-->>Retry: 503 / TimeoutRejectedException (Try #2 failed)

    Note over Retry: Backoff + Jitter (~2.0 s), attempts Try #3 with SAME Key = K1
    Retry->>CB: Try #3 (SAME Idempotency-Key = K1)
    Note over CB: Circuit is OPEN! Rejects in 0 ms (ZERO network calls)
    CB--xRetry: BrokenCircuitException (0 ms)
    Note over Retry: BrokenCircuitException is NOT in ShouldHandle -> stops Retry loop immediately!
    Retry--xHandler: BrokenCircuitException

    Note over Handler: Layer 1 Fallback (Controlled Fail Fast):<br/>throw BankingGatewayIntegrationException -> RFC 9457 HTTP 503
    Handler-->>Client: HTTP 503 Service Unavailable, Retry-After: 15<br/>ProblemDetails (errorCode: "banking_gateway.unavailable")

    Note over Client,Bank: PHASE 2 - OPEN: Subsequent taxpayer request hits open breaker (0 ms Fail Fast)

    Client->>Handler: POST /api/v1/tax-payment-instructions/{id2}/qr-codes (Idempotency-Key: K2)
    Handler->>Retry: RegisterQrPaymentInstructionAsync(instruction2, idempotencyKey = K2, ct)
    Retry->>CB: Try #1 (Key = K2)
    CB--xRetry: BrokenCircuitException in 0 ms (Banking gateway is NOT called)
    Retry--xHandler: BrokenCircuitException
    Handler-->>Client: HTTP 503 Service Unavailable (< 5 ms), Retry-After: 15<br/>ProblemDetails (errorCode: "banking_gateway.unavailable")

    Note over CB,Bank: PHASE 3 - BreakDuration (15 s) elapsed -> OPEN -> HALF-OPEN (1 Probe Request)

    Client->>Handler: POST /api/v1/tax-payment-instructions/{id3}/qr-codes (Idempotency-Key: K3)
    Handler->>Retry: RegisterQrPaymentInstructionAsync(instruction3, idempotencyKey = K3, ct)
    Retry->>CB: Probe Request (Key = K3)
    CB->>Bank: POST /api/legacy/zlecenie-qr (PRZELEW_QR_REQ_DTO, Idempotency-Key: K3)

    alt Banking gateway recovered (HTTP 200 OK, KOD_BL == 0)
        Bank-->>CB: HTTP 200 OK (PRZELEW_QR_ODP_DTO: KOD_BL = 0, NR_REF_BANK = "ELIXIR/2026/12/88412")
        Note over CB: Probe succeeded -> HALF-OPEN -> CLOSED (normal traffic resumed)
        CB-->>Retry: HTTP 200 OK
        Retry-->>Handler: BankTransferDispatchRef("ELIXIR/2026/12/88412")
        Handler-->>Client: HTTP 200 OK (TaxPaymentInstructionDto, status: "QrCodeGenerated")
    else Banking gateway still degraded (HTTP 503 or AttemptTimeout 2.0 s)
        Bank-->>CB: HTTP 503 Service Unavailable (or AttemptTimeout 2.0 s)
        Note over CB: Probe failed -> HALF-OPEN -> OPEN (resets BreakDuration = 15 s)
        CB--xRetry: BrokenCircuitException / 503
        Retry--xHandler: Failure -> Layer 1 Fallback
        Handler-->>Client: HTTP 503 Service Unavailable, Retry-After: 15<br/>ProblemDetails (errorCode: "banking_gateway.unavailable")
    end
```

---

### Resilience Policy Matrix Across All `TaxPayingPlatform` Outgoing Ports


| Pipeline Parameter | `ClientPaymentAndQrCode -> Polish Mobile Banking Gateway` (Primary ACL Write) | `TaxObligationManagement -> ClientPaymentAndQrCode` (Internal Sync Write) | `MultichannelNotification -> ClientPaymentAndQrCode` (Internal Sync Read) | `MultichannelNotification -> Email / SMS / Push Gateways` (External Conformist) |
| :--- | :--- | :--- | :--- | :--- |
| **Outgoing Port & Adapter** | `IPolishBankingQrGatewayPort` (`PolishBankingQrAcl` / `PolishBankingHttpAdapter`) | `IClientPaymentInstructionPort` (`HttpClientPaymentInstructionAdapter`, planned) | `IClientPaymentStatusQueryPort` (`HttpClientPaymentStatusAdapter` — Tolerant Reader) | `INotificationChannelGatewayPort` (thin Conformist delivery adapter) |
| **Target Endpoint** | `POST /api/legacy/zlecenie-qr` (and receipt verify) | `POST /api/v1/tax-payment-instructions` | `GET /api/v1/tax-payment-instructions/{instructionId}` | External provider REST/SMTP endpoints |
| **Idempotency** | Required `Idempotency-Key` (passed into port before Retry) | Required `Idempotency-Key` (UUID header per `openapi-client-payment.yaml`) | `GET` (safe & idempotent) | Provider `MessageId` / `NotificationId` deduplication key |
| **5. AttemptTimeout** | `2.0 s` | `1.5 s` | `0.6 s` (aligned with `FF-07` `p95 < 400 ms`) | `2.5 s` |
| **4a. Bulkhead (Permit / Queue)** | `30 / 15` | `40 / 20` | `60 / 30` | `25 / 15` |
| **4b. Circuit Breaker** | `50%` in `30 s`, Min: `10`, Break: `15 s` | `50%` in `30 s`, Min: `10`, Break: `15 s` | `50%` in `20 s`, Min: `15`, Break: `10 s` | `50%` in `30 s`, Min: `10`, Break: `20 s` |
| **3a. Retry** | `3` retries (`Base: 1.0 s`, `UseJitter: true`) | `2` retries (`Base: 0.5 s`, `UseJitter: true`) | `2` retries (`Base: 0.2 s`, `UseJitter: true`) | `2` retries (`Base: 1.0 s`, `UseJitter: true`) |
| **3b. ShouldHandle** | **RETRY:** `502`, `503`, `504`, `408`, `429`, `Timeout`, `Network`.<br>**NO RETRY:** `BrokenCircuitException`, `400`, `401`, `403`, `404`, `409`, `422`, `KOD_BL = -11` (`payment_instruction.qr_code_generation_failed`), `-22` (`payment_instruction.deadline_expired`), `-33` (`payment_instruction.verification_failed`) | **RETRY:** `502`, `503`, `504`, `408`, `429`, `Timeout`, `Network`.<br>**NO RETRY:** `BrokenCircuitException`, `400` (`payment_instruction.validation_failed`), `404` (`payment_instruction.not_found`), `409` (`payment_instruction.idempotency_conflict`), `422` (`payment_instruction.*`) | **RETRY:** `502`, `503`, `504`, `408`, `429`, `Timeout`, `Network`.<br>**NO RETRY:** `BrokenCircuitException`, `400` (`payment_instruction.validation_failed`), `404` (`payment_instruction.not_found`) | **RETRY:** `502`, `503`, `504`, `408`, `429`, `Timeout`, `Network`.<br>**NO RETRY:** `BrokenCircuitException`, `400`, `401`, `403`, `422` (invalid recipient address/phone) |
| **2. TotalRequestTimeout** | `16.0 s` (`> 4 × 2.0 + 7.0 = 15.0 s`) | `7.0 s` (`> 3 × 1.5 + 1.5 = 6.0 s`) | `2.8 s` (`> 3 × 0.6 + 0.6 = 2.4 s`) | `11.5 s` (`> 3 × 2.5 + 3.0 = 10.5 s`) |
| **1. Fallback** | **Controlled Fail Fast:** `BankingGatewayIntegrationException` -> `HTTP 503` + `Retry-After: 15` + `errorCode: "banking_gateway.unavailable"` (never fake a bank dispatch ref!) | **Store & Forward:** persist approved settlement locally as `PendingPaymentInstructionSync` (`HTTP 202`) and synchronize asynchronously via `MonthlyTaxSettlementApproved` | **Stale Cache Fallback:** return last cached `ClientPaymentStatusResponseDto` snapshot (Tolerant Reader) so reminder scheduling degrades gracefully | **Channel Failover:** switch from `NotificationPreferences.Primary` to `NotificationPreferences.Fallback` (`Primary != Fallback` per Lab 2 VO); if both fail, queue for async retry |

---

## 5. `ShouldHandle` Error Classification Catalog

| HTTP Status / Legacy Fault | RFC 9457 `errorCode` / `KOD_BL` | `IsRetriable` (`ShouldHandle`) | Counts Toward Circuit Breaker? | Architectural Justification |
| :--- | :--- | :--- | :--- | :--- |
| `TimeoutRejectedException` / `HttpRequestException` / `SocketException` | Transport / `AttemptTimeout` (`2.0 s`) | **YES** (`true`) | **YES** | Transient network drop or hung bank socket; safe to retry with the same `Idempotency-Key`. |
| `502 Bad Gateway`, `503 Service Unavailable`, `504 Gateway Timeout` | `banking_gateway.unavailable` | **YES** (`true`) | **YES** | Temporary upstream outage or restart; use Exponential Backoff + Jitter. |
| `408 Request Timeout`, `429 Too Many Requests` | Rate limit / slow request | **YES** (`true`, honor `Retry-After` if within `TotalRequestTimeout`) | **YES** | Temporary throttling; retry only when `Retry-After` fits inside the remaining timeout budget. |
| `BrokenCircuitException` | Open circuit (`0 ms`) | **NO** (`false`) | N/A (already open) | Must immediately exit the Retry loop and trigger Layer 1 Fallback (`HTTP 503` + `Retry-After: 15`). |
| `400 Bad Request` | `payment_instruction.validation_failed` | **NO** (`false`) | **NO** | Permanent contract/Value Object violation (e.g., invalid 26-digit `MicroAccountNumber` or currency). |
| `401 Unauthorized` / `403 Forbidden` | Auth / credential error | **NO** (`false`) | **NO** | Retrying invalid credentials wastes budget and risks credential lockout. |
| `404 Not Found` | `payment_instruction.not_found` | **NO** (`false`) | **NO** | Aggregate does not exist; retrying will always return `404`. |
| `409 Conflict` | `payment_instruction.idempotency_conflict` | **NO** (`false`) | **NO** | Permanent payload mismatch for an already-used `Idempotency-Key`; client must fix request. |
| `422 Unprocessable Entity` | `payment_instruction.qr_code_generation_failed` (`KOD_BL = -11`) | **NO** (`false`) | **NO** | Business rule `INV-04` failure (invalid amount, micro-account checksum, or QR payload). Must never trip the Circuit Breaker. |
| `422 Unprocessable Entity` | `payment_instruction.deadline_expired` (`KOD_BL = -22`) | **NO** (`false`) | **NO** | Business rule `INV-02` failure (statutory `PaymentDeadline` surpassed). Retrying cannot turn back time. |
| `422 Unprocessable Entity` | `payment_instruction.verification_failed` (`KOD_BL = -33`) | **NO** (`false`) | **NO** | Business rule `INV-01`/`INV-03`/`INV-05`/`INV-06` failure (already `Paid` or invalid ZUS/US receipt). |

---
