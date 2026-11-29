# Strategic Design: Subdomain Classification, Context Map, and Anti-Corruption Layer Specification

---

## Stage 1: Subdomain Classification and Bounded Context Canvas

### 1. Bounded Contexts and Subdomain Classification

| Context | Classification (Core / Supporting / Generic) | Main Aggregates (from Lab 2 and Event Storming) | Business Justification | Module Microarchitecture |
| :--- | :--- | :--- | :--- | :--- |
| ClientPaymentAndQrCode | Core | TaxPaymentInstruction (child entity: BankTransferAttempt), ClientPortalAccount | Competitors in Polish small-business accounting usually email static PDF summaries and raw 26-digit micro-account numbers, which causes manual transfer mistakes and missed ZUS/US deadlines. Automated Polish banking QR code generation, transfer lifecycle tracking, deadline enforcement, and receipt verification directly differentiate TaxPayingPlatform on the market. | Rich Domain Model + Clean Architecture (with lightweight CQRS): chosen because TaxPaymentInstruction enforces a 6-state lifecycle state machine, strict business invariants, and fast database-free domain unit tests alongside separated tracked writes and AsNoTracking reads. |
| TaxObligationManagement | Supporting | MonthlyTaxSettlement, ClientTaxProfile, AccountantAccount | Recording monthly VAT/PIT/ZUS obligations, assigning taxpayer micro-accounts, and handling declaration amendments are legally necessary to run the platform, but follow fixed Polish statutory rules rather than creating a unique market advantage. | Transaction Script / Active Record (simple 2-3 layers, candidate to refactor to Rich Domain Model if amendment rules grow): chosen because recording and approving monthly tax ledgers is mainly structured validation and workflow persistence without a complex payment state machine. |
| MultichannelNotification | Generic | TaxNotification | Sending payment notifications, deadline reminders, and primary-to-fallback channel retries across email, SMS, push, and chatbot is a standard problem solved the same way across industries by existing messaging providers. | Integration / Adapter behind a port: chosen because message delivery is delegated to external messaging gateways while our code stays thin and focuses on NotificationPreferences failover orchestration. |

### 2. Bounded Context Canvas: ClientPaymentAndQrCode (Core Context)

| Canvas Section | Specification |
| :--- | :--- |
| 1. Name and Purpose | ClientPaymentAndQrCode: converts approved monthly tax obligations into scannable Polish banking QR payment instructions, guides the taxpayer through initiating a mobile bank transfer before the statutory deadline, verifies ZUS/US payment receipt confirmation, and flags overdue obligations. |
| 2. Strategic Classification | Core Subdomain: primary customer-facing differentiator reducing taxpayer friction, transfer typos, and late tax penalties. Implemented as a Rich Domain Model in Clean Architecture with lightweight CQRS (ICommandHandler / IQueryHandler) and its own database schema (client_payment). |
| 3. Ubiquitous Language Glossary | - TaxPaymentInstruction: Aggregate Root representing a single taxpayer's payable tax obligation and its lifecycle (Pending -> QrCodeGenerated -> QrCodeDisplayed -> TransferInitiated -> Paid or Overdue).<br>- EncodedBankingQrCode: Immutable Value Object holding the validated 26-digit micro-account, positive amount, uppercase tax authority code, generation timestamp, and standardized Polish banking QR payload.<br>- BankTransferAttempt: Child entity recording each mobile banking transfer initiation (BankingApplicationName, InitiatedAt, IsConfirmed).<br>- MicroAccountNumber: Value Object representing a taxpayer's 26-digit Polish individual tax micro-account validated via modulo-97 checksum.<br>- TaxAmount: Value Object pairing a non-negative monetary value with a 3-letter ISO currency code (e.g., PLN).<br>- TaxAuthorityCode: Short identifier of the Polish tax form or authority target (e.g., US-VAT7, US-PIT5, ZUS-DRA).<br>- PaymentDeadline: Statutory cut-off date and time (DateTimeOffset) after which transfers and confirmations are rejected as expired.<br>- PaymentReceiptReference: Taxpayer-supplied ZUS/US confirmation identifier (minimum 5 characters) required to transition an instruction to Paid. |
| 4. Business Rules (Lab 2 Invariants) | - INV-01 (PaymentVerificationFailedException): Cannot regenerate a banking payment QR code once TaxPaymentInstruction is Paid.<br>- INV-02 (TaxPaymentDeadlineExpiredException): Cannot initiate a bank transfer or confirm payment if currentTime > PaymentDeadline or Status is Overdue.<br>- INV-03 (PaymentVerificationFailedException): Confirming payment requires a generated QR code and a non-empty ZUS/US PaymentReceiptReference of at least 5 characters.<br>- INV-04 (QrCodeGenerationFailedException): QR code generation requires ObligationAmount > 0, a strictly 26-digit numeric MicroAccountNumber, and a non-empty TaxAuthorityCode.<br>- INV-05 (PaymentVerificationFailedException): Cannot mark an instruction as Overdue while currentTime <= PaymentDeadline or after it is Paid.<br>- INV-06 (PaymentVerificationFailedException): Cannot delete an instruction whose status is Paid or TransferInitiated (delete guard enforced in EnsureCanBeDeleted). |
| 5. Incoming Communication | CQRS Commands: CreateTaxPaymentInstructionCommand, GenerateBankingPaymentQrCodeCommand, InitiateBankTransferViaQrCodeCommand, ConfirmTaxPaymentCompletionCommand, MarkTaxObligationAsOverdueCommand, DeleteTaxPaymentInstructionCommand.<br>CQRS Queries (AsNoTracking): GetAllTaxPaymentInstructionsQuery, GetTaxPaymentInstructionByIdQuery, GetTaxPaymentInstructionsByClientIdQuery.<br>Subscribed Domain Events (from TaxObligationManagement): MonthlyTaxSettlementApproved (policy: generate banking payment QR code), TaxObligationAmountCorrected (invalidate old QR code and regenerate). |
| 6. Outgoing Communication | Published Domain Events: PaymentQrCodeGenerated, QrCodeGenerationFailed, TaxPaymentQrCodeDisplayed, TaxTransferInitiatedInBankingApp, TaxObligationMarkedAsPaid, TaxPaymentDeadlineExpired, TaxObligationMarkedAsOverdue.<br>Outbound Driven Port: IPolishBankingQrGatewayPort (communicating with the external Polish mobile banking gateway via ACL). |
| 7. Dependencies | - TaxObligationManagement [U]: consumes OHS + Published Language events (MonthlyTaxSettlementApproved, TaxObligationAmountCorrected) and shares immutable Value Objects via Shared Kernel (TaxAmount, MicroAccountNumber).<br>- MultichannelNotification [D]: acts as upstream supplier of payment status and deadline data for urgent reminders.<br>- Polish Mobile Banking Application [External U]: protected by a full Anti-Corruption Layer (ACL) in Infrastructure/Acl. |

---

## Stage 2: Context Map Diagram

### 1. Context Map (TaxPayingPlatform)

```mermaid
flowchart LR
    subgraph Platform["TaxPayingPlatform (Modular Monolith)"]
        TOM["TaxObligationManagement<br/>(Supporting)<br/>[U]"]
        CPQ["ClientPaymentAndQrCode<br/>(Core)<br/>[D] to TOM and Banking / [U] to Notifications"]
        MCN["MultichannelNotification<br/>(Generic)<br/>[D]"]
    end

    subgraph External["External Systems"]
        BANK["Polish Mobile Banking Application<br/>(Legacy Bank QR and Transfer Gateway)<br/>[External U]"]
        EMAIL_SMS["Email and SMS Messaging Gateway<br/>[External U]"]
        PUSH_BOT["Push and Chatbot Messaging Gateway<br/>[External U]"]
    end

    TOM -->|"OHS + Published Language<br/>[U] -> [D]<br/>(MonthlyTaxSettlementApproved, TaxObligationAmountCorrected)"| CPQ
    TOM <-->|"Shared Kernel<br/>(TaxAmount, MicroAccountNumber only)"| CPQ
    TOM -->|"OHS + Published Language<br/>[U] -> [D]<br/>(MonthlyTaxSettlementApproved)"| MCN
    CPQ -->|"Customer-Supplier<br/>[U] -> [D]<br/>(Payment status and deadline reminder feed)"| MCN
    BANK -->|"Anti-Corruption Layer (ACL)<br/>[External U] -> [D]<br/>(IPolishBankingQrGatewayPort + Translator)"| CPQ
    EMAIL_SMS -->|"Conformist<br/>[External U] -> [D]<br/>(Thin delivery adapter)"| MCN
    PUSH_BOT -->|"Conformist<br/>[External U] -> [D]<br/>(Thin delivery adapter)"| MCN
```

### 2. Context Map Relationship Rationale Table

| Relationship ([U] -> [D]) | Pattern | Who Dictates the Model | Why This Pattern Was Chosen | Main Risk |
| :--- | :--- | :--- | :--- | :--- |
| TaxObligationManagement [U] -> ClientPaymentAndQrCode [D] | Open Host Service (OHS) + Published Language | Upstream (TaxObligationManagement) publishes a versioned, stable event contract (schemaVersion: 1). | Multiple downstream contexts (ClientPaymentAndQrCode and MultichannelNotification) react to MonthlyTaxSettlementApproved and TaxObligationAmountCorrected; one published contract avoids separate point-to-point integrations. | Backward-compatibility and schema versioning discipline are required when new tax fields are added. |
| TaxObligationManagement [U] -> MultichannelNotification [D] | Open Host Service (OHS) + Published Language | Upstream (TaxObligationManagement). | Reuses the exact same published settlement event contract to trigger the policy: whenever Monthly tax settlement is approved, send tax payment notification. | Notification payload bloat if upstream includes full accounting ledger details instead of minimal snapshots. |
| TaxObligationManagement <-> ClientPaymentAndQrCode | Shared Kernel | Both teams jointly (governed by shared code ownership). | TaxAmount and MicroAccountNumber have identical mathematical and Polish statutory semantics (26 digits + modulo-97 checksum, ISO currency) in both contexts; duplicating checksum logic risks inconsistent validation. | Scope creep: adding entities (like ClientTaxProfile or TaxPaymentInstruction) into the kernel would create a distributed monolith and couple releases. |
| ClientPaymentAndQrCode [U] -> MultichannelNotification [D] | Customer-Supplier | Upstream (ClientPaymentAndQrCode), with downstream able to negotiate requirements in the internal backlog. | Both contexts live within the same organization. MultichannelNotification depends on payment status and approaching or expired deadlines to send urgent reminders and can request extra fields during sprint planning. | Scheduling bottleneck if the Core payment team prioritizes QR and banking features over notification team backlog requests. |
| Polish Mobile Banking Application [External U] -> ClientPaymentAndQrCode [D] | Anti-Corruption Layer (ACL) | Downstream (ClientPaymentAndQrCode) protects its own Ubiquitous Language and translates the foreign contract at the boundary. | External Polish banking and settlement gateways expose legacy abbreviated Polish schemas (NRB_MIKRO, KWOTA_PLN, DATA_TERM), culture-sensitive string amounts, and numeric error codes (KOD_BL = -11, -22, -33) that would pollute our Core domain model. | Maintenance and testing overhead of keeping the translator and adapter updated whenever the external bank gateway changes its contract. |
| Email and SMS Messaging Gateway [External U] -> MultichannelNotification [D] | Conformist | External Upstream provider completely dictates its API contract. | MultichannelNotification is a Generic subdomain and modern email/SMS providers offer clean, well-documented REST/SMTP APIs; building a full translating ACL adds cost with no competitive benefit (a thin adapter behind a port is enough). | Vendor API deprecation or breaking changes force direct updates inside the notification adapter. |
| Push and Chatbot Messaging Gateway [External U] -> MultichannelNotification [D] | Conformist | External Upstream provider completely dictates its webhook/REST contract. | Commodity push and chatbot messaging APIs use clean JSON payloads in a Generic subdomain; adopting their concepts inside a thin adapter keeps implementation cost low. | Lock-in to provider-specific delivery status semantics if switching chatbot or push vendors later. |

### 3. Shared Kernel Contents Policy

To prevent the Shared Kernel from turning into a hidden monolith, it is strictly limited to two immutable, dependency-free Value Objects defined in docs/architecture/aggregates-and-invariants.md:

1. TaxAmount: decimal Value, string Currency, invariant Value >= 0 and valid 3-letter ISO currency code.
2. MicroAccountNumber: string Value, invariant strictly 26 digits with Polish modulo-97 checksum validation.

Explicit exclusions: no aggregates (TaxPaymentInstruction, MonthlyTaxSettlement), no entities (BankTransferAttempt, ClientTaxProfile), no DomainException base classes, and zero external NuGet packages (no EF Core, no JSON attributes) may enter the Shared Kernel.

---

## Stage 3: Anti-Corruption Layer (ACL) Specification

Protected Boundary: ClientPaymentAndQrCode (Downstream [D], Core) <- Polish Mobile Banking Application / Legacy Bank QR Gateway (External Upstream [U]).

### 1. ACL Runtime Flow Diagram (Happy Path and Error Paths)

```mermaid
sequenceDiagram
    participant App as Command Handler (.Application)
    participant Port as IPolishBankingQrGatewayPort (.Application/Ports)
    participant Acl as PolishBankingQrAcl (.Infrastructure/Acl)
    participant Trans as PolishBankingModelTranslator (.Infrastructure/Acl)
    participant Adapt as PolishBankingHttpAdapter (.Infrastructure/Acl)
    participant Ext as Polish Mobile Banking Gateway [External U]

    App->>Port: RegisterQrPaymentInstructionAsync(instruction, ct)
    Port->>Acl: Dispatch via DI
    Acl->>Trans: ToBankRequestDto(instruction)
    Note right of Trans: Uses EncodedBankingQrCode VO, CultureInfo.InvariantCulture, DATA_TERM=yyyyMMdd, KWOTA_PLN=F2
    Trans-->>Acl: PRZELEW_QR_REQ_DTO

    Acl->>Adapt: WyslijZlecenieQrAsync(PRZELEW_QR_REQ_DTO, ct)
    Adapt->>Ext: POST /api/legacy/zlecenie-qr

    alt Success (KOD_BL == 0)
        Ext-->>Adapt: PRZELEW_QR_ODP_DTO (KOD_BL=0, NR_REF_BANK="ELIXIR/2026/11/88412")
        Adapt-->>Acl: PRZELEW_QR_ODP_DTO
        Acl->>Trans: ToDispatchRef(responseDto)
        Trans-->>Acl: BankTransferDispatchRef("ELIXIR/2026/11/88412")
        Acl-->>App: BankTransferDispatchRef
    else Business Error: Expired Deadline (KOD_BL == -22)
        Ext-->>Adapt: PRZELEW_QR_ODP_DTO (KOD_BL=-22)
        Adapt-->>Acl: PRZELEW_QR_ODP_DTO
        Acl->>Trans: ToException(-22, instruction)
        Trans-->>Acl: TaxPaymentDeadlineExpiredException
        Acl-->>App: throw TaxPaymentDeadlineExpiredException
    else Transport Failure / Timeout
        Ext--xAdapt: TimeoutException / HttpRequestException
        Adapt-->>Acl: throw BankingGatewayIntegrationException
        Acl-->>App: throw BankingGatewayIntegrationException (retry candidate)
    end
```

### 2. Domain Port Contract

- File path: TaxPayingPlatform.ClientPaymentAndQrCode.Application/Ports/IPolishBankingQrGatewayPort.cs
- Namespace: TaxPayingPlatform.ClientPaymentAndQrCode.Application.Ports
- Boundary rule: The port belongs strictly to the Application layer and uses zero foreign DTO types (PRZELEW_QR_*_DTO) or external error codes (KOD_BL).
- Supporting port types:
  - public sealed record BankTransferDispatchRef(string BankReferenceNumber)
  - public sealed record BankTransferReceiptConfirmation(string ReceiptReference, DateTimeOffset ConfirmedAtUtc)
  - public sealed class BankingGatewayIntegrationException(string message, Exception? innerException = null) : Exception(message, innerException)
- Interface name: public interface IPolishBankingQrGatewayPort
- Method 1: Task<BankTransferDispatchRef> RegisterQrPaymentInstructionAsync(TaxPaymentInstruction instruction, CancellationToken cancellationToken = default)
  - Purpose: Registers an encoded tax payment QR instruction in the external Polish banking gateway.
  - Exceptions: throws QrCodeGenerationFailedException when gateway rejects QR payload or micro-account (KOD_BL = -11); throws TaxPaymentDeadlineExpiredException when deadline expired (KOD_BL = -22); throws BankingGatewayIntegrationException on timeout, outage, or unknown error code.
- Method 2: Task<BankTransferReceiptConfirmation> VerifyTransferReceiptAsync(Guid instructionId, string receiptReference, CancellationToken cancellationToken = default)
  - Purpose: Verifies a ZUS/US payment receipt reference against the external banking gateway.
  - Exceptions: throws PaymentVerificationFailedException when gateway rejects the receipt reference (KOD_BL = -33); throws BankingGatewayIntegrationException on timeout, outage, or unknown error code.

### 3. Foreign Fields and Error Codes Mapping Table (PolishBankingModelTranslator)

All foreign DTO classes (PRZELEW_QR_REQ_DTO, PRZELEW_QR_ODP_DTO, POTW_ZUS_ODP_DTO), PolishBankingModelTranslator, PolishBankingHttpAdapter, and PolishBankingQrAcl live strictly inside TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure/Acl/ with the internal sealed modifier.

| Foreign Field / Error Code (PRZELEW_QR_*_DTO / POTW_ZUS_ODP_DTO) | Foreign Type | Our Domain / Port Type (ClientPaymentAndQrCode) | Translation and Validation Rule |
| :--- | :--- | :--- | :--- |
| NRB_MIKRO (e.g., "12345678901234567890123456") | string | EncodedBankingQrCode.MicroAccountNumber (Lab 2 Value Object) | Strip spaces and hyphens; must be strictly 26 digits sourced from instruction.EncodedQrCode.MicroAccountNumber. If EncodedQrCode is null, throw QrCodeGenerationFailedException. |
| KWOTA_PLN (e.g., "1450.75") | string | EncodedBankingQrCode.Amount (Lab 2 Value Object) | Format Amount.ToString("F2", CultureInfo.InvariantCulture) so a dot decimal separator is always used regardless of OS locale; parse back with NumberStyles.Number and CultureInfo.InvariantCulture. |
| KOD_URZ (e.g., "US-VAT7") | string | EncodedBankingQrCode.TaxAuthorityCode (Lab 2 Value Object) | Pass normalized uppercase instruction.EncodedQrCode.TaxAuthorityCode. |
| CIAG_QR (e.g., "\|\|PL\|12345678901234567890123456\|145075\|US-VAT7\|\|\|") | string | EncodedBankingQrCode.Payload (Lab 2 Value Object) | Pass exact ZBP 2D QR payload string from instruction.EncodedQrCode.Payload. |
| DATA_TERM (e.g., "20261120") | string | TaxPaymentInstruction.PaymentDeadline (DateTimeOffset) | Format UTC date as yyyyMMdd using CultureInfo.InvariantCulture; parse incoming DATA_POTW with DateTimeOffset.ParseExact(..., "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal). |
| NR_REF_BANK (e.g., "ELIXIR/2026/11/88412") | string | BankTransferDispatchRef | Mapped when KOD_BL == 0; reject empty or whitespace reference with BankingGatewayIntegrationException. |
| KOD_BL == 0 | int | Success (BankTransferDispatchRef / BankTransferReceiptConfirmation) | No exception thrown. |
| KOD_BL == -11 | int | QrCodeGenerationFailedException (payment_instruction.qr_code_generation_failed) | Bank gateway rejected the QR payload or 26-digit tax micro-account checksum. |
| KOD_BL == -22 | int | TaxPaymentDeadlineExpiredException (payment_instruction.deadline_expired) | Bank settlement cut-off or statutory tax payment deadline has already expired. |
| KOD_BL == -33 | int | PaymentVerificationFailedException (payment_instruction.verification_failed) | Bank gateway rejected the ZUS/US receipt reference or flagged a verification conflict. |
| KOD_BL (any other != 0) | int | BankingGatewayIntegrationException | Technical integration error; raw KOD_BL value appears only in the technical message and never leaks into Domain. |