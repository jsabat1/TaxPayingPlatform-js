# Aggregates, Value Objects, Domain Exceptions, and Invariants (`TaxPayingPlatform`)

## 1. Value Objects Catalog

| Ubiquitous Language | Component Attributes and Types | Self-Validation Rules | Example Domain Operation |
| :--- | :--- | :--- | :--- |
| `EncodedBankingQrCode` | `MicroAccountNumber` (`string`), `Amount` (`decimal`), `TaxAuthorityCode` (`string`), `Payload` (`string`), `GeneratedAt` (`DateTimeOffset`) | `Amount > 0`; `MicroAccountNumber` must be strictly 26 numeric digits; `TaxAuthorityCode` cannot be empty (normalized uppercase); builds standardized ZBP 2D `Payload` (`\|\|PL\|<26-digits>\|<grosze>\|<authority>\|\|\|`). | `public EncodedBankingQrCode WithUpdatedTimestamp(DateTimeOffset newTime) => new(MicroAccountNumber, Amount, TaxAuthorityCode, newTime)` |
| `TaxAmount` | `Value` (`decimal`), `Currency` (`string`) | `Value >= 0`; `Currency` must be a valid 3-letter ISO-4217 code (e.g., `PLN`). | `public TaxAmount Add(TaxAmount other) => new(Value + other.Value, Currency)` |
| `MicroAccountNumber` | `Value` (`string`) | Cannot be empty; must be strictly 26 numeric digits with Polish modulo-97 checksum validation. | `public string FormatWithSpaces()` |
| `NotificationPreferences` | `Primary` (`ChannelType`), `Fallback` (`ChannelType`) | `Primary` cannot equal `Fallback` (cannot fall back from email to email). | `public NotificationPreferences UpdateFallback(ChannelType newFallback)` |

---

## 2. Strongly-Typed Identifiers (Target Domain Glossary)

* `TaxPaymentInstructionId` – identifies the `TaxPaymentInstruction` aggregate root (currently stored as `Guid Id` in `TaxPaymentInstruction`).
* `ClientId` – identifies the taxpayer (`Guid ClientId`).
* `BankTransferAttemptId` – identifies the `BankTransferAttempt` child entity (`Guid Id`).
* `NotificationId` – identifies dispatches in the `MultichannelNotification` bounded context.
* `MonthlyTaxSettlementId` – references the approved settlement from `TaxObligationManagement` by ID only (`Guid MonthlyTaxSettlementId`, zero cross-service FK).

---

## 3. Core Aggregate Root & Child Entity (`ClientPaymentAndQrCode.Domain`)

### `TaxPaymentInstruction` (Aggregate Root, `public sealed class`)
- Encapsulated state (`private set` / `{ get; }`, private parameterless constructor for EF Core, zero public setters, zero ORM attributes).
- Private child collection `private readonly List<BankTransferAttempt> _transferAttempts = new();` exposed exclusively as `IReadOnlyCollection<BankTransferAttempt> TransferAttempts`.
- Lifecycle states (`TaxPaymentStatus`): `Pending` -> `QrCodeGenerated` -> `QrCodeDisplayed` -> `TransferInitiated` -> `Paid` | `Overdue`.
- Domain operations:
  - `GenerateBankingPaymentQrCode()`
  - `DisplayTaxPaymentQrCode()`
  - `InitiateBankTransferViaQrCode(string bankingApplicationName, DateTimeOffset initiatedAt)`
  - `ConfirmTaxPaymentCompletion(string receiptReference, DateTimeOffset confirmedAt)`
  - `MarkTaxObligationAsOverdue(DateTimeOffset currentTime)`
  - `EnsureCanBeDeleted()`

### `BankTransferAttempt` (Child Entity, `public sealed class`)
- Created and confirmed exclusively through `TaxPaymentInstruction` (`internal` constructor and `internal void MarkAsConfirmed()`).
- Properties: `Guid Id { get; }`, `string BankingApplicationName { get; }`, `DateTimeOffset InitiatedAt { get; }`, `bool IsConfirmed { get; private set; }`.

---

## 4. Domain Exceptions Catalog (`TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions`)

All concrete domain exceptions are `public sealed`, inherit from abstract `DomainException`, and carry a machine-readable `snake_case` `Code`:

| Exception Class | `Code` (`snake_case`) | Trigger Condition |
| :--- | :--- | :--- |
| `QrCodeGenerationFailedException` | `payment_instruction.qr_code_generation_failed` | `ObligationAmount <= 0`, `MicroAccountNumber` is not 26 digits, empty `TaxAuthorityCode`, missing `EncodedQrCode` on ACL translation, or banking gateway `KOD_BL = -11`. |
| `TaxPaymentDeadlineExpiredException` | `payment_instruction.deadline_expired` | Transfer initiation or payment confirmation attempted after `PaymentDeadline` or while `Overdue`, or banking gateway `KOD_BL = -22`. |
| `PaymentVerificationFailedException` | `payment_instruction.verification_failed` | Regenerating QR when `Paid`, missing QR before display/transfer/confirm, receipt reference shorter than 5 chars, marking `Overdue` before deadline or when `Paid`, deleting when `Paid`/`TransferInitiated`, or banking gateway `KOD_BL = -33`. |
| `TaxPaymentInstructionNotFoundException` | `payment_instruction.not_found` | Command targets a `TaxPaymentInstruction` ID that does not exist in the repository. |

---

## 5. Business Invariants (`INV-01` .. `INV-06`)

| ID | Rule Enforced by `TaxPaymentInstruction` | Domain Exception |
| :--- | :--- | :--- |
| `INV-01` | Cannot regenerate a banking payment QR code once the tax obligation is marked as `Paid`. | `PaymentVerificationFailedException` |
| `INV-02` | Cannot initiate a bank transfer or confirm payment if `currentTime > PaymentDeadline` or status is `Overdue`. | `TaxPaymentDeadlineExpiredException` |
| `INV-03` | Payment confirmation requires an existing `EncodedBankingQrCode` and a non-empty ZUS/US `PaymentReceiptReference` of at least 5 characters. | `PaymentVerificationFailedException` |
| `INV-04` | QR code generation requires `ObligationAmount > 0`, a strictly 26-digit numeric `MicroAccountNumber`, and a non-empty `TaxAuthorityCode`. | `QrCodeGenerationFailedException` |
| `INV-05` | Cannot mark a tax obligation as `Overdue` before `PaymentDeadline` has expired or after it is `Paid`. | `PaymentVerificationFailedException` |
| `INV-06` | Cannot delete a `TaxPaymentInstruction` whose status is `Paid` or `TransferInitiated` (enforced via `EnsureCanBeDeleted()`). | `PaymentVerificationFailedException` |
