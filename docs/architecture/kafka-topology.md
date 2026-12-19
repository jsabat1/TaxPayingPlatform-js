# Apache Kafka Topology, Event-Driven Integration and AI Agent Contract (`TaxPayingPlatform`)

---

## 1. Main Business Process Workflow Diagram (Mermaid)

**Business Process:** *Monthly Tax Settlement Approval -> Polish Banking QR Payment Instruction Generation -> Multichannel Taxpayer Notification & Payment Settlement Closure*

The diagram below traces the complete lifecycle from the accountant's HTTP call (`POST /api/v1/monthly-tax-settlements/{settlementId}/approvals`), through local database persistence and Apache Kafka topics, to all three microservices — covering the **Happy Path**, the **Business Rejection Path** (domain invariant / banking gateway error emitting a failure event), and the **Poison Pill Path** (malformed JSON routed directly to `.dlq`).

```mermaid
sequenceDiagram
    actor Client as Accountant / Taxpayer Portal UI
    participant TOM as TaxObligationManagement<br/>(Producer & Consumer -<br/>taxpaying-tax-obligation-cg)
    participant TOM_DB as MSSQL Schema<br/>tax_obligation.*
    participant KAFKA as Apache Kafka 3.9 (KRaft)<br/>taxpaying-kafka:29092
    participant CPQ as ClientPaymentAndQrCode<br/>(Consumer - taxpaying-client-payment-cg<br/>& Producer)
    participant CPQ_DB as MSSQL Schema<br/>client_payment.*
    participant BANK as Polish Mobile Banking Gateway<br/>(via IPolishBankingQrGatewayPort ACL)
    participant MCN as MultichannelNotification<br/>(Consumer -<br/>taxpaying-multichannel-notification-cg)
    participant MCN_DB as MSSQL Schema<br/>multichannel_notification.*
    participant DLQ as Dead Letter Topics (.dlq)<br/>acks=all, Retention 30d

    Note over Client,TOM_DB: STEP 1 - Trigger: Accountant approves monthly VAT/PIT/ZUS settlement
    Client->>TOM: POST /api/v1/monthly-tax-settlements/{settlementId}/approvals<br/>Header: Idempotency-Key (UUID)
    TOM->>TOM_DB: Save MonthlyTaxSettlement (Status = Approved)
    TOM->>KAFKA: Produce MonthlyTaxSettlementApproved<br/>Topic: tax-obligation.settlement-events.v1<br/>Key = MonthlyTaxSettlementId (acks=all, idempotence=true)
    TOM-->>Client: 202 Accepted (Location: /api/v1/monthly-tax-settlements/{settlementId})

    Note over KAFKA,MCN_DB: STEP 2a - Fan-Out #1: MultichannelNotification tracks approved settlement
    KAFKA->>MCN: Consume MonthlyTaxSettlementApproved<br/>Group: taxpaying-multichannel-notification-cg (EnableAutoCommit = false)
    MCN->>MCN_DB: INSERT multichannel_notification.TaxNotifications<br/>(Type = SettlementApproved, Status = Recorded) + SaveChangesAsync()
    MCN->>KAFKA: Manual Commit(offset + 1)

    Note over KAFKA,BANK: STEP 2b - Fan-Out #2: ClientPaymentAndQrCode creates instruction & generates ZBP QR code
    KAFKA->>CPQ: Consume MonthlyTaxSettlementApproved<br/>Group: taxpaying-client-payment-cg<br/>(EnableAutoCommit = false, fresh CreateAsyncScope per message)

    alt Happy Path - Valid JSON + INV-04 satisfied + Banking Gateway KOD_BL == 0
        CPQ->>CPQ: new TaxPaymentInstruction(Pending)<br/>GenerateBankingPaymentQrCode() -> EncodedBankingQrCode (QrCodeGenerated)
        CPQ->>BANK: RegisterQrPaymentInstructionAsync(instruction, ct) via ACL
        BANK-->>CPQ: BankTransferDispatchRef (e.g. ELIXIR/2026/12/88412)
        CPQ->>CPQ_DB: INSERT client_payment.TaxPaymentInstructions (Status = QrCodeGenerated)<br/>SaveChangesAsync()
        CPQ->>KAFKA: Produce PaymentQrCodeGenerated<br/>Topic: client-payment.instruction-events.v1<br/>Key = InstructionId (acks=all)
        CPQ->>KAFKA: Manual Commit(offset + 1) on tax-obligation.settlement-events.v1

        Note over KAFKA,MCN_DB: STEP 3 - Downstream consumers react to PaymentQrCodeGenerated
        par MultichannelNotification (taxpaying-multichannel-notification-cg)
            KAFKA->>MCN: Consume PaymentQrCodeGenerated<br/>Group: taxpaying-multichannel-notification-cg
            MCN->>MCN_DB: INSERT multichannel_notification.TaxNotifications<br/>(frozen QR payload, Primary -> Fallback channel) + SaveChangesAsync()
            MCN->>KAFKA: Manual Commit(offset + 1)
        and TaxObligationManagement (taxpaying-tax-obligation-cg)
            KAFKA->>TOM: Consume PaymentQrCodeGenerated<br/>Group: taxpaying-tax-obligation-cg
            TOM->>TOM_DB: UPDATE tax_obligation.MonthlyTaxSettlements<br/>(PaymentInstructionId, PaymentStatus = QrCodeGenerated) + SaveChangesAsync()
            TOM->>KAFKA: Manual Commit(offset + 1)
        end

        Note over Client,MCN_DB: STEP 4 - Taxpayer confirms ZUS/US payment completion
        Client->>CPQ: POST /api/v1/tax-payment-instructions/{instructionId}/payment-confirmations<br/>Header: Idempotency-Key (UUID)
        CPQ->>CPQ_DB: UPDATE client_payment.TaxPaymentInstructions (Status = Paid, ReceiptReference)<br/>SaveChangesAsync()
        CPQ->>KAFKA: Produce TaxObligationMarkedAsPaid<br/>Topic: client-payment.instruction-events.v1<br/>Key = InstructionId (acks=all)
        CPQ-->>Client: 200 OK (TaxPaymentInstructionDto, Status = Paid)
        par TaxObligationManagement (taxpaying-tax-obligation-cg)
            KAFKA->>TOM: Consume TaxObligationMarkedAsPaid (taxpaying-tax-obligation-cg)
            TOM->>TOM_DB: UPDATE tax_obligation.MonthlyTaxSettlements (PaymentStatus = Paid) + SaveChangesAsync()
            TOM->>KAFKA: Manual Commit(offset + 1)
        and MultichannelNotification (taxpaying-multichannel-notification-cg)
            KAFKA->>MCN: Consume TaxObligationMarkedAsPaid (taxpaying-multichannel-notification-cg)
            MCN->>MCN_DB: Cancel pending overdue reminders + INSERT Paid confirmation + SaveChangesAsync()
            MCN->>KAFKA: Manual Commit(offset + 1)
        end

    else Error Path 1 (Business Rejection) - INV-04 / QrCodeGenerationFailedException or Banking KOD_BL = -11 / -22
        CPQ->>CPQ_DB: INSERT client_payment.TaxPaymentInstructions (Status = Pending / Overdue)<br/>SaveChangesAsync()
        CPQ->>KAFKA: Produce QrCodeGenerationFailed (NOT .dlq!)<br/>Topic: client-payment.instruction-events.v1<br/>Key = InstructionId (acks=all)
        CPQ->>KAFKA: Manual Commit(offset + 1) on tax-obligation.settlement-events.v1

        par TaxObligationManagement (taxpaying-tax-obligation-cg)
            KAFKA->>TOM: Consume QrCodeGenerationFailed (taxpaying-tax-obligation-cg)
            TOM->>TOM_DB: UPDATE tax_obligation.MonthlyTaxSettlements<br/>(Status = RequiresCorrection, FailureCode) + SaveChangesAsync()
            TOM->>KAFKA: Manual Commit(offset + 1)
        and MultichannelNotification (taxpaying-multichannel-notification-cg)
            KAFKA->>MCN: Consume QrCodeGenerationFailed (taxpaying-multichannel-notification-cg)
            MCN->>MCN_DB: INSERT urgent Accountant/Client correction alert + SaveChangesAsync()
            MCN->>KAFKA: Manual Commit(offset + 1)
        end

    else Error Path 2 (Poison Pill) - Broken JSON (JsonException) or Empty Aggregate ID
        Note over CPQ,DLQ: 0 retries! Preserve raw Value + Key + diagnostic x-original-* / x-exception-* headers
        CPQ->>DLQ: Produce raw message to tax-obligation.settlement-events.v1.dlq (acks=all)
        DLQ-->>CPQ: Broker ACK confirmed
        CPQ->>KAFKA: Manual Commit(offset + 1) to unblock main partition (no Head-of-Line Blocking)
    end
```

---

## 2. Service Integration Description & Topic Topology

### 2.1 Step-by-Step Process Walkthrough

1. **Process Start (`TaxObligationManagement` — Producer):**
   An accountant approves a client's monthly tax declaration (`US-VAT7`, `US-PIT5`, or `ZUS-DRA`) via `POST /api/v1/monthly-tax-settlements/{settlementId}/approvals` with a mandatory `Idempotency-Key` header. `TaxObligationManagement` persists `MonthlyTaxSettlement` (`Status = Approved`) in `tax_obligation.MonthlyTaxSettlements`, publishes `MonthlyTaxSettlementApproved` to `tax-obligation.settlement-events.v1` with `Key = MonthlyTaxSettlementId`, and returns **`202 Accepted`** immediately.
2. **Independent Event Fan-Out (`tax-obligation.settlement-events.v1`):**
   - **`ClientPaymentAndQrCode` (`group.id = taxpaying-client-payment-cg`):** Opens a fresh DI scope per message, instantiates `TaxPaymentInstruction` in `Pending`, executes `GenerateBankingPaymentQrCode()` (enforcing `INV-04`: positive amount, 26-digit Polish tax micro-account, non-empty uppercase authority code -> creates immutable `EncodedBankingQrCode`), and registers the QR payload via `IPolishBankingQrGatewayPort` (ACL).
     - On **success**, it saves `client_payment.TaxPaymentInstructions` (`Status = QrCodeGenerated`) via `SaveChangesAsync()`, publishes `PaymentQrCodeGenerated` (`Key = InstructionId`) to `client-payment.instruction-events.v1`, and calls `_consumer.Commit(result)`.
     - On **business rejection** (`QrCodeGenerationFailedException`, `TaxPaymentDeadlineExpiredException`, or legacy bank `KOD_BL = -11 / -22`), it saves the non-generated instruction in `client_payment.TaxPaymentInstructions`, publishes the domain failure event `QrCodeGenerationFailed` (`Key = InstructionId`) to `client-payment.instruction-events.v1`, and calls `_consumer.Commit(result)`. Business rejections are **never** sent to `.dlq`.
     - On **Poison Pill** (`JsonException` or invalid/empty IDs), it performs **0 retries**, writes the exact unchanged raw bytes + key + diagnostic headers to `tax-obligation.settlement-events.v1.dlq` (`acks = all`), and commits the main offset **only after** the DLQ broker ACK succeeds.
   - **`MultichannelNotification` (`group.id = taxpaying-multichannel-notification-cg`):** Independently consumes `MonthlyTaxSettlementApproved`, persists a settlement-tracking record in `multichannel_notification.TaxNotifications` (`SaveChangesAsync()`), and then calls `_consumer.Commit(result)`.
3. **Downstream Processing (`client-payment.instruction-events.v1`):**
   - **`MultichannelNotification` (`group.id = taxpaying-multichannel-notification-cg`):** Reads `PaymentQrCodeGenerated` (saves and dispatches QR payment notification via `NotificationPreferences.Primary` with failover to `Fallback`), `QrCodeGenerationFailed` (saves and dispatches an urgent correction alert to the accountant/client), and `TaxObligationMarkedAsPaid` (cancels pending deadline reminders and saves a payment receipt confirmation) in `multichannel_notification.TaxNotifications` before manual `Commit`.
   - **`TaxObligationManagement` (`group.id = taxpaying-tax-obligation-cg`):** Reads `PaymentQrCodeGenerated`, `QrCodeGenerationFailed`, and `TaxObligationMarkedAsPaid`, updates the local payment status projection in `tax_obligation.MonthlyTaxSettlements` (`QrCodeGenerated`, `RequiresCorrection`, or `Paid` with `PaymentReceiptReference`), and calls manual `Commit` after `SaveChangesAsync()`.
4. **Payment Completion Closure (`ClientPaymentAndQrCode` — Producer):**
   When the taxpayer confirms payment via `POST /api/v1/tax-payment-instructions/{instructionId}/payment-confirmations` (enforcing `INV-02` and `INV-03`), `ClientPaymentAndQrCode` saves `Status = Paid` and confirmed `BankTransferAttempt` in `client_payment.*` and emits `TaxObligationMarkedAsPaid` (`Key = InstructionId`) onto `client-payment.instruction-events.v1`.

### 2.2 Why Event-Driven Architecture (Apache Kafka KRaft) Instead of Synchronous HTTP?

| Architectural Driver | Synchronous HTTP Chain (Anti-Pattern Here) | Event-Driven Development with Apache Kafka (Chosen) |
| :--- | :--- | :--- |
| **Temporal Coupling & Availability** | Approving a monthly settlement would block until `ClientPaymentAndQrCode`, the external Polish Mobile Banking Gateway, and external Email/SMS/Push providers all respond online at the same second. An SMTP or banking outage during the 20th/25th tax deadline spike would break accounting approvals. | `TaxObligationManagement` saves locally, emits `MonthlyTaxSettlementApproved`, and responds `202 Accepted` in milliseconds. Downstream consumers catch up asynchronously once external gateways recover. |
| **Growth Coupling (Inversion of Dependencies)** | Adding a future `TaxAuditAnalytics` or `AccountantDashboard` microservice would require modifying and redeploying `TaxObligationManagement` and `ClientPaymentAndQrCode`. | New services attach an independent consumer group (`group.id`) to the existing immutable fact stream with **zero changes** in upstream producers. |
| **Replay & Auditability (Kafka vs. RabbitMQ)** | RabbitMQ deletes messages immediately after `ACK` — a new audit/analytics service cannot replay historical tax approvals or payment confirmations. | Apache Kafka's append-only Commit Log retains events (14–30 days; extensible via Tiered Storage `KIP-405` for multi-year statutory tax audits) and allows new groups to replay from `Offset = 0`. *(RabbitMQ remains a valid alternative only for priority-based SMS/2FA work queues inside `MultichannelNotification`, not as the primary domain event backbone.)* |
| **Per-Aggregate Ordering & Isolation (`FF-05`)** | Point-to-point retries across services can deliver state updates out of order and encourage shared DTO assemblies. | Deterministic Murmur2 partitioning by aggregate ID (`MonthlyTaxSettlementId` / `InstructionId`) guarantees strict per-aggregate event ordering while preserving 100% database (`tax_obligation.*`, `client_payment.*`, `multichannel_notification.*`) and code isolation. |

### 2.3 Compact Kafka Topic Topology Table

| Topic | Producer | Partition Key | Consumer Groups (`group.id`) | `.dlq` Topic and Error Handling |
| :--- | :--- | :--- | :--- | :--- |
| **`tax-obligation.settlement-events.v1`** | `TaxObligationManagement` | `MonthlyTaxSettlementId` (`Guid` string) | `taxpaying-client-payment-cg` (`ClientPaymentAndQrCode`), `taxpaying-multichannel-notification-cg` (`MultichannelNotification`) | **`tax-obligation.settlement-events.v1.dlq`** (`delete`, 30d retention, SRE alert).<br>• **Poison Pill** (`JsonException`, empty IDs): 0 retries -> publish raw payload + diagnostic headers (`acks=all`) -> `Commit` main offset.<br>• **Transient DB/HTTP 503**: non-blocking retry topics (`.retry-5s` -> `.retry-1m` -> `.dlq`) or short Polly retry before DLQ.<br>• **Business rejection** (`INV-04` / `KOD_BL=-11,-22`): **NOT DLQ** -> emit `QrCodeGenerationFailed` on `client-payment.instruction-events.v1`. |
| **`client-payment.instruction-events.v1`** | `ClientPaymentAndQrCode` | `InstructionId` (`Guid` string) | `taxpaying-multichannel-notification-cg` (`MultichannelNotification`), `taxpaying-tax-obligation-cg` (`TaxObligationManagement`) | **`client-payment.instruction-events.v1.dlq`** (`delete`, 30d retention, SRE alert).<br>• **Poison Pill** (`JsonException`, missing required snapshot fields): 0 retries -> publish raw payload + diagnostic headers (`acks=all`) -> `Commit` main offset.<br>• **Transient SMTP/SMS/DB error**: non-blocking retry topics (`.retry-5s` -> `.retry-1m` -> `.dlq`), plus `NotificationPreferences` Primary->Fallback failover in `MultichannelNotification`. |

### 2.4 Broker, Partitioning, Durability & Retention Standards

* **Local Docker Broker (`docker-compose.yml`):** `taxpaying-kafka` (`apache/kafka:3.9.0` in native **KRaft** mode, zero ZooKeeper). Containers inside `taxpaying-internal-net` connect to `taxpaying-kafka:29092` (`Kafka__BootstrapServers`); host tools/tests connect to `localhost:9092`; Kafka UI runs at `http://localhost:8085`.
* **Partition Sizing (Dev vs. Prod):** **3 partitions** in local `docker-compose.yml`; **12 partitions** in production (calculated via `N = max(T/p, T/c)` for monthly 20th/25th ZUS/US deadline peaks: e.g., `T = 1200 msg/s`, single-consumer SQL write speed `c ≈ 150 msg/s` -> `8` minimum, rounded to `12` for growth headroom and clean divisibility across 2, 3, 4, or 6 consumer pods; active pods per group `≤ N`).
* **Durability (Prod):** `acks = all` (`-1`), `enable.idempotence = true`, `Replication Factor = 3`, `min.insync.replicas = 2`, `unclean.leader.election.enable = false` (durability over availability for financial/tax facts). Local single-node dev uses `RF = 1` per `docker-compose.yml`.
* **Consumer Rebalancing & Commit:** `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, `AutoOffsetReset = Earliest`, `PartitionAssignmentStrategy = CooperativeSticky` (incremental rebalance without Stop-the-World), tuned `max.poll.interval.ms` (never block the consume loop with unbounded HTTP/SQL waits).
* **Retention Policy:** `cleanup.policy = delete` with `14 days` retention on `tax-obligation.settlement-events.v1`, `30 days` on `client-payment.instruction-events.v1` and all `*.dlq` topics. *(Future Option: enable Kafka Tiered Storage `KIP-405` with `remote.storage.enable = true` and `local.retention.ms = 3d` / `retention.ms = 365d+` for long-term Polish statutory tax audits. Log Compaction `cleanup.policy = compact` + `Value = null` tombstones is reserved only for future reference-data snapshot topics such as `tax-obligation.client-tax-profile-snapshots.v1`.)*

---

## 3. Complete Data, Event and Rule Model for the AI Agent

> **Microservice Isolation Rule (`FF-05`):** Each microservice defines its own local copy of the integration event records inside its `*.Application/IntegrationEvents/` (or `*.Infrastructure/Messaging/Contracts/`) folder using the **exact C# record names, property names, types, and JSON camelCase names** below. **NEVER** create a shared cross-service project reference between `TaxObligationManagement`, `ClientPaymentAndQrCode`, and `MultichannelNotification`.

### 3.1 Common Metadata Envelope & JSON Serialization Rules

* Serialize and deserialize all integration events with `System.Text.Json` using **camelCase** (`JsonSerializerDefaults.Web` / `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`) and `JsonStringEnumConverter` (never integer enum values).
* Every integration event carries five mandatory metadata properties:
  * `Guid EventId` — unique event UUID (used as deduplication key in future `InboxMessages` table).
  * `string EventType` — stable versioned contract identifier (`taxpaying.<context>.<event-name>.v1`).
  * `DateTimeOffset OccurredOnUtc` — UTC timestamp when the domain fact occurred.
  * `string CorrelationId` — end-to-end distributed trace / correlation ID (also copied into Kafka header `correlation-id`).
  * `string PartitionKey` — deterministic aggregate ID string matching `Message<string, string>.Key`.
* **Zero Callback Storms:** Every event embeds a frozen business snapshot (`ObligationAmount`, `Currency`, `MicroAccountNumber`, `TaxAuthorityCode`, `PaymentDeadline`, QR payload, components/attempts) so consumers never call the producer back over HTTP.

---

### 3.2 Event #1 (Success): `MonthlyTaxSettlementApprovedIntegrationEvent`

* **Topic:** `tax-obligation.settlement-events.v1`
* **Producer:** `TaxObligationManagement`
* **Consumers:** `ClientPaymentAndQrCode` (`taxpaying-client-payment-cg`), `MultichannelNotification` (`taxpaying-multichannel-notification-cg`)
* **Kafka `Message.Key` (Partition Key):** `MonthlyTaxSettlementId.ToString()`
* **`EventType`:** `"taxpaying.tax-obligation.monthly-tax-settlement-approved.v1"`

#### Strict C# Record Definition

```csharp
public sealed record TaxObligationComponentSnapshot(
    string TaxFormCode,
    string Description,
    decimal Amount);

public sealed record MonthlyTaxSettlementApprovedIntegrationEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid MonthlyTaxSettlementId,
    Guid ClientId,
    string SettlementPeriod,
    decimal ObligationAmount,
    string Currency,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    IReadOnlyList<TaxObligationComponentSnapshot> Components);
```

#### Sample JSON Payload

```json
{
  "eventId": "01941a2b-7c12-7a40-9f11-82c41e001001",
  "eventType": "taxpaying.tax-obligation.monthly-tax-settlement-approved.v1",
  "occurredOnUtc": "2026-12-01T10:14:55.120Z",
  "correlationId": "corr-vat7-202612-8d7c6b5a",
  "partitionKey": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "monthlyTaxSettlementId": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "settlementPeriod": "2026-11",
  "obligationAmount": 1450.75,
  "currency": "PLN",
  "microAccountNumber": "12345678901234567890123456",
  "taxAuthorityCode": "US-VAT7",
  "paymentDeadline": "2026-12-25T23:59:59Z",
  "components": [
    {
      "taxFormCode": "VAT-7",
      "description": "Output VAT payable for November 2026",
      "amount": 1350.75
    },
    {
      "taxFormCode": "VAT-7-ADJ",
      "description": "Prior-period input VAT correction",
      "amount": 100.00
    }
  ]
}
```

---

### 3.3 Event #2 (Success): `PaymentQrCodeGeneratedIntegrationEvent`

* **Topic:** `client-payment.instruction-events.v1`
* **Producer:** `ClientPaymentAndQrCode`
* **Consumers:** `MultichannelNotification` (`taxpaying-multichannel-notification-cg`), `TaxObligationManagement` (`taxpaying-tax-obligation-cg`)
* **Kafka `Message.Key` (Partition Key):** `InstructionId.ToString()`
* **`EventType`:** `"taxpaying.client-payment.payment-qr-code-generated.v1"`

#### Strict C# Record Definition

```csharp
public sealed record EncodedBankingQrCodeSnapshot(
    string MicroAccountNumber,
    decimal Amount,
    string Currency,
    string TaxAuthorityCode,
    string Payload,
    DateTimeOffset GeneratedAtUtc);

public sealed record PaymentQrCodeGeneratedIntegrationEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid InstructionId,
    Guid MonthlyTaxSettlementId,
    Guid ClientId,
    decimal ObligationAmount,
    string Currency,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    string Status,
    string BankReferenceNumber,
    EncodedBankingQrCodeSnapshot EncodedQrCode);
```

#### Sample JSON Payload

```json
{
  "eventId": "01941a2b-8f34-7b11-a210-82c41e001002",
  "eventType": "taxpaying.client-payment.payment-qr-code-generated.v1",
  "occurredOnUtc": "2026-12-01T10:15:00.410Z",
  "correlationId": "corr-vat7-202612-8d7c6b5a",
  "partitionKey": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "instructionId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "monthlyTaxSettlementId": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "obligationAmount": 1450.75,
  "currency": "PLN",
  "microAccountNumber": "12345678901234567890123456",
  "taxAuthorityCode": "US-VAT7",
  "paymentDeadline": "2026-12-25T23:59:59Z",
  "status": "QrCodeGenerated",
  "bankReferenceNumber": "ELIXIR/2026/12/88412",
  "encodedQrCode": {
    "microAccountNumber": "12345678901234567890123456",
    "amount": 1450.75,
    "currency": "PLN",
    "taxAuthorityCode": "US-VAT7",
    "payload": "||PL|12345678901234567890123456|145075|US-VAT7|||",
    "generatedAtUtc": "2026-12-01T10:15:00Z"
  }
}
```

---

### 3.4 Event #3 (Business Failure Event): `QrCodeGenerationFailedIntegrationEvent`

* **Topic:** `client-payment.instruction-events.v1`
* **Producer:** `ClientPaymentAndQrCode`
* **Consumers:** `TaxObligationManagement` (`taxpaying-tax-obligation-cg`), `MultichannelNotification` (`taxpaying-multichannel-notification-cg`)
* **Kafka `Message.Key` (Partition Key):** `InstructionId.ToString()`
* **`EventType`:** `"taxpaying.client-payment.qr-code-generation-failed.v1"`
* **Allowed `FailureCode` values:** Matches `DomainException.Code` (`"payment_instruction.qr_code_generation_failed"` for `INV-04` / `KOD_BL = -11`, `"payment_instruction.deadline_expired"` for `INV-02` / `KOD_BL = -22`, `"payment_instruction.verification_failed"` for `INV-01`). Never emit raw banking `KOD_BL` integers (`FF-04`).

#### Strict C# Record Definition

```csharp
public sealed record QrCodeGenerationFailedIntegrationEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid InstructionId,
    Guid MonthlyTaxSettlementId,
    Guid ClientId,
    decimal ObligationAmount,
    string Currency,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    string FailureCode,
    string FailureReason,
    bool IsRetriable);
```

#### Sample JSON Payload

```json
{
  "eventId": "01941a2b-9d02-7c90-88f1-82c41e001003",
  "eventType": "taxpaying.client-payment.qr-code-generation-failed.v1",
  "occurredOnUtc": "2026-12-01T10:15:02.085Z",
  "correlationId": "corr-vat7-202612-b4e19c33",
  "partitionKey": "c5d6e7f8-1234-4a5b-8c9d-0e1f2a3b4c5d",
  "instructionId": "c5d6e7f8-1234-4a5b-8c9d-0e1f2a3b4c5d",
  "monthlyTaxSettlementId": "b4e19c33-7a21-4098-9d12-3f4e5a6b7c8d",
  "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "obligationAmount": 1450.75,
  "currency": "PLN",
  "microAccountNumber": "123456789012",
  "taxAuthorityCode": "US-VAT7",
  "paymentDeadline": "2026-12-25T23:59:59Z",
  "failureCode": "payment_instruction.qr_code_generation_failed",
  "failureReason": "Polish tax microaccount must consist of exactly 26 digits.",
  "isRetriable": false
}
```

---

### 3.5 Event #4 (Success — Lifecycle Closure): `TaxObligationMarkedAsPaidIntegrationEvent`

* **Topic:** `client-payment.instruction-events.v1`
* **Producer:** `ClientPaymentAndQrCode` (emitted upon `ConfirmTaxPaymentCompletionCommand` / `POST /api/v1/tax-payment-instructions/{instructionId}/payment-confirmations`)
* **Consumers:** `TaxObligationManagement` (`taxpaying-tax-obligation-cg`), `MultichannelNotification` (`taxpaying-multichannel-notification-cg`)
* **Kafka `Message.Key` (Partition Key):** `InstructionId.ToString()`
* **`EventType`:** `"taxpaying.client-payment.tax-obligation-marked-as-paid.v1"`

#### Strict C# Record Definition

```csharp
public sealed record BankTransferAttemptSnapshot(
    Guid AttemptId,
    string BankingApplicationName,
    DateTimeOffset InitiatedAtUtc,
    bool IsConfirmed);

public sealed record TaxObligationMarkedAsPaidIntegrationEvent(
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredOnUtc,
    string CorrelationId,
    string PartitionKey,
    Guid InstructionId,
    Guid MonthlyTaxSettlementId,
    Guid ClientId,
    decimal ObligationAmount,
    string Currency,
    string MicroAccountNumber,
    string TaxAuthorityCode,
    DateTimeOffset PaymentDeadline,
    string Status,
    string PaymentReceiptReference,
    DateTimeOffset ConfirmedAtUtc,
    IReadOnlyList<BankTransferAttemptSnapshot> TransferAttempts);
```

#### Sample JSON Payload

```json
{
  "eventId": "01944c10-2a44-7e31-91aa-82c41e001004",
  "eventType": "taxpaying.client-payment.tax-obligation-marked-as-paid.v1",
  "occurredOnUtc": "2026-12-10T14:25:01.040Z",
  "correlationId": "corr-pay-20261210-7c9e6679",
  "partitionKey": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "instructionId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "monthlyTaxSettlementId": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "obligationAmount": 1450.75,
  "currency": "PLN",
  "microAccountNumber": "12345678901234567890123456",
  "taxAuthorityCode": "US-VAT7",
  "paymentDeadline": "2026-12-25T23:59:59Z",
  "status": "Paid",
  "paymentReceiptReference": "RECEIPT-ZUS-2026-9981",
  "confirmedAtUtc": "2026-12-10T14:25:00Z",
  "transferAttempts": [
    {
      "attemptId": "9a1b2c3d-4e5f-6789-abcd-ef0123456789",
      "bankingApplicationName": "mBank Mobile",
      "initiatedAtUtc": "2026-12-10T14:20:00Z",
      "isConfirmed": true
    }
  ]
}
```

---

### 3.6 Poison Pill Dead Letter Queue (`.dlq`) Diagnostic Envelope

When a consumer catches a non-retriable deserialization or schema error (`JsonException`, empty payload, or `Guid.Empty` aggregate ID), it preserves the **original key** and **exact unchanged raw JSON `Value`**, and attaches all 8 diagnostic headers before producing to `<topic>.dlq` (`acks = all`):

```json
{
  "topic": "tax-obligation.settlement-events.v1.dlq",
  "key": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "headers": {
    "x-original-topic": "tax-obligation.settlement-events.v1",
    "x-original-partition": "1",
    "x-original-offset": "425",
    "x-consumer-group": "taxpaying-client-payment-cg",
    "x-exception-type": "System.Text.Json.JsonException",
    "x-exception-message": "The JSON value could not be converted to System.Decimal. Path: $.obligationAmount",
    "x-failed-at-utc": "2026-12-01T10:18:11.204Z",
    "correlation-id": "corr-vat7-202612-8d7c6b5a"
  },
  "value": "{\"eventId\":\"01941a2b-7c12-7a40-9f11-82c41e001001\",\"monthlyTaxSettlementId\":\"8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b\",\"obligationAmount\":\"NONE\"}"
}
```

---

## 4. Mandatory Implementation Rules for the AI Agent

When generating `Confluent.Kafka` producers, consumers, and handlers in the next lab, the AI agent MUST strictly enforce these rules (also mirrored in `AGENTS.md`):

1. **Deterministic Partition Key (`Message.Key`):** Always set `Message<string, string>.Key` to the exact aggregate root ID (`MonthlyTaxSettlementId.ToString()` on `tax-obligation.settlement-events.v1`; `InstructionId.ToString()` on `client-payment.instruction-events.v1`). NEVER publish with `Key = null`, a random `EventId`, or a low-cardinality field (e.g., `TaxAuthorityCode`). Always attach `event-type` and `correlation-id` Kafka headers and configure producer `Acks = Acks.All` and `EnableIdempotence = true`.
2. **Manual Offset Commit After Local DB Commit (At-Least-Once):** Always configure consumers with `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, `PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky`, and unique per-service `GroupId` (`taxpaying-<context>-cg`). Call `_consumer.Commit(result)` **strictly after** `await dbContext.SaveChangesAsync(ct)` succeeds — never before.
3. **Fresh DI Scope Per Message in `BackgroundService`:** Every Kafka `BackgroundService` is a Singleton and MUST open a fresh scoped service provider per consumed message (`await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();`) to resolve `DbContext`, repositories, and handlers. Never inject scoped services directly into a `BackgroundService` constructor.
4. **Poison Pill Routing to `.dlq` vs. Business Failures:** On non-retriable deserialization or schema errors (`JsonException`, null/empty payload, `Guid.Empty` ID), perform **0 retries**, produce the unchanged raw `Value` + original `Key` + all 8 `x-original-*` / `x-exception-*` / `correlation-id` headers to `<topic>.dlq` with `Acks = Acks.All`, and call `_consumer.Commit(result)` on the main partition **only after** the DLQ write is acknowledged. Business rejections (`QrCodeGenerationFailedException`, `TaxPaymentDeadlineExpiredException`) must emit `QrCodeGenerationFailedIntegrationEvent`, never `.dlq`.
5. **Clean Architecture, `FF-01`/`FF-04`/`FF-05` & Outbox Readiness:** Place all `Confluent.Kafka` producers, consumers, and serializers inside `*.Infrastructure/Messaging/` marked `internal sealed`, behind clean ports in `*.Application/Ports/` (zero `Confluent.Kafka` in `*.Domain` or `*.Application`). In Lab 10, direct producer calls are used temporarily to demonstrate the Dual-Write hazard; once the Transactional Outbox (`OutboxMessages`) is introduced in Lab 8/11, CQRS command handlers must **never** call `ProduceAsync` directly.

### 4.1 Code-Generation Placement Blueprint (`ClientPaymentAndQrCode` Reference)

To generate Kafka producers and consumers without guessing paths or configuration keys:
* **Configuration key (`docker-compose.yml`):** `Kafka:BootstrapServers` (`Kafka__BootstrapServers=taxpaying-kafka:29092` in Docker, `localhost:9092` on host).
* **Application Layer (`.Application`):**
  * `Ports/IIntegrationEventPublisher.cs` (`public interface IIntegrationEventPublisher` — zero `Confluent.Kafka` types)
  * `IntegrationEvents/` (exact C# `sealed record` types from Section 3)
* **Infrastructure Layer (`.Infrastructure/Messaging/`, all `internal sealed`):**
  * `KafkaOptions.cs` (binds `Kafka` config section)
  * `KafkaIntegrationEventPublisher.cs` (implements `IIntegrationEventPublisher` with `Acks.All`, `EnableIdempotence = true`, `Key = PartitionKey`, `event-type` & `correlation-id` headers)
  * `KafkaDeadLetterPublisher.cs` (publishes raw Poison Pill payload + 8 diagnostic headers to `<topic>.dlq` with `Acks.All`)
  * `MonthlyTaxSettlementApprovedConsumer.cs` (`BackgroundService` using `IServiceScopeFactory.CreateAsyncScope()`, `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, `PartitionAssignmentStrategy.CooperativeSticky`, manual `_consumer.Commit(result)` strictly after `SaveChangesAsync()` or `.dlq` ACK)
