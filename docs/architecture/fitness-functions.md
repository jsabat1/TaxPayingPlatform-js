# Architectural Fitness Functions Specification (`TaxPayingPlatform`)

## 1. Classification of Fitness Functions (3-Axis Taxonomy)

Following Ford, Parsons, Kua & Sadalage (*Building Evolutionary Architectures*, 2nd ed.), our seven automated guards (`FF-01` .. `FF-07`) protect `TaxPayingPlatform` across all three architectural verification axes:

| Category (Scope + Method + Moment) | Guard IDs | Control Question in `TaxPayingPlatform` | Verification Tool | Execution Moment | Consequence on Violation |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Atomic + Static + Triggered** | `FF-01`, `FF-02`, `FF-03`, `FF-04` | Do `TaxPayingPlatform.ClientPaymentAndQrCode.Domain`, `.Application`, and `.Infrastructure.Acl` preserve Clean Architecture layer rules, domain invariant encapsulation, CQRS visibility, and ACL tightness? | `NetArchTest.Rules` (1.3.2) + `System.Reflection` in xUnit (`CleanArchitectureGuardTests`) | Locally (`dotnet test`) and on every Pull Request in CI | Build fails immediately; merge is blocked with failing type names. |
| **Atomic + Static + Triggered** | `FF-05` | Are `ClientPaymentAndQrCode`, `TaxObligationManagement`, and `MultichannelNotification` 100% isolated in code (zero direct cross-service `<ProjectReference>` or namespace imports) and in SQL (`client_payment.*`, `tax_obligation.*`, `multichannel_notification.*`)? | `NetArchTest.Rules` + SQL schema-isolation check (`sys.foreign_keys`) | On every `dotnet test` run and database migration in CI | CI pipeline stops whenever a cross-service reference or cross-schema FK/JOIN is introduced. |
| **Atomic + Dynamic + Triggered** | `FF-06` | Do 100% of HTTP requests/responses on `/api/v1/tax-payment-instructions/*` match the JSON Schemas, Value Object constraints, status codes, and RFC 9457 `ProblemDetails` format in `docs/contracts/openapi-client-payment.yaml`? | `WebApplicationFactory<Program>` integration/contract tests + `Spectral` OpenAPI linter | In CI pipeline prior to container image build/publish | Release of a contract-breaking service image is blocked. |
| **Holistic + Dynamic + Continuous** | `FF-07` | Under live and retry traffic on `/api/v1/tax-payment-instructions/*`, does the service sustain `p95 < 400 ms`, HTTP `5xx < 0.5%`, and `0` duplicate payment instructions / QR registrations / transfer attempts for repeated `Idempotency-Key` headers? | `OpenTelemetry` + `Prometheus` SLO alerts + `k6` load tests + idempotency integration tests | Continuously in production and in CI staging load/resilience suites | SLO alert fires, Circuit Breaker trips on banking gateway degradation, release gate fails. |

---

## 2. Stage 1 & Stage 2: Static Architectural Guards (`FF-01` .. `FF-05`)

All five static guards target verified projects, namespaces, aggregates, invariants, CQRS handlers, and ACL types from `TaxPayingPlatform.slnx`, `docs/architecture/aggregates-and-invariants.md`, `docs/architecture/stateDiagram-TaxPaymentInstruction.md`, and `docs/architecture/context-map.md`.

| ID | Guard name | Scope (Layer / Namespace) | Verifiable rule (Technical predicate) | What AI / developer mistake does it stop? | Verification tool |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **FF-01** | Technology purity of the Domain layer | `TaxPayingPlatform.ClientPaymentAndQrCode.Domain` (assembly of `TaxPaymentInstruction`) | No type in `TaxPayingPlatform.ClientPaymentAndQrCode.Domain.*` may have a dependency on any of: `TaxPayingPlatform.ClientPaymentAndQrCode.Application`, `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure`, `TaxPayingPlatform.ClientPaymentAndQrCode.Presentation`, `Microsoft.EntityFrameworkCore`, `Microsoft.AspNetCore`, `System.Net.Http`, `Confluent.Kafka`, `System.ComponentModel.DataAnnotations.Schema`, or `System.Text.Json`. Zero external NuGet `<PackageReference>` items in `TaxPayingPlatform.ClientPaymentAndQrCode.Domain.csproj`. | Prevents an AI assistant or developer from adding EF Core `[Table]`, `[Key]`, `[Column(TypeName = "decimal(18,2)")]` attributes, `HttpClient`, or JSON/ASP.NET dependencies directly onto `TaxPaymentInstruction`, `BankTransferAttempt`, or `EncodedBankingQrCode`. | `NetArchTest.Rules` in `CleanArchitectureGuardTests` (`FF01_*`) |
| **FF-02** | Encapsulation of invariants (`INV-01` .. `INV-06`) in aggregates, entities, and Value Objects | `TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates` (`TaxPaymentInstruction`), `.Domain.Entities` (`BankTransferAttempt`), `.Domain.ValueObjects` (`EncodedBankingQrCode`; plus planned VOs `TaxAmount`, `MicroAccountNumber` and `MultichannelNotification.Domain` `NotificationPreferences`), and `.Domain.Exceptions` | 1. No non-abstract, non-`Exception` class/record in `*.Domain` may declare any property with a `public` mutable setter (`p.SetMethod is not null && p.SetMethod.IsPublic && !IsInitOnly(p.SetMethod)`).<br>2. Child collections (`TaxPaymentInstruction._transferAttempts`) must be stored in `private readonly List<T>` fields and exposed strictly as `IReadOnlyCollection<T>` (`TransferAttempts`).<br>3. Every concrete class in `*.Domain.Exceptions` (`PaymentVerificationFailedException`, `QrCodeGenerationFailedException`, `TaxPaymentDeadlineExpiredException`, `TaxPaymentInstructionNotFoundException`) must be `sealed`, inherit from `DomainException`, and expose a `snake_case` `Code`.<br>Protects Lab 2 invariants: `INV-01` (no QR regeneration when `Paid`), `INV-02` (no transfer/confirmation after `PaymentDeadline` or when `Overdue`), `INV-03` (minimum 5-char ZUS/US `PaymentReceiptReference` + existing QR), `INV-04` (`ObligationAmount > 0`, 26-digit `MicroAccountNumber`, non-empty `TaxAuthorityCode`), `INV-05` (no `Overdue` before deadline or when `Paid`), and `INV-06` (delete guard in `EnsureCanBeDeleted()` for `Paid` / `TransferInitiated`). | Prevents an anemic domain model such as `public TaxPaymentStatus Status { get; set; }` or `public List<BankTransferAttempt> TransferAttempts { get; set; }`, which would let controllers set `instruction.Status = TaxPaymentStatus.Paid` and bypass `GenerateBankingPaymentQrCode()`, `InitiateBankTransferViaQrCode()`, `ConfirmTaxPaymentCompletion()`, `MarkTaxObligationAsOverdue()`, and `EnsureCanBeDeleted()`. | `System.Reflection` + `NetArchTest.Rules` in `CleanArchitectureGuardTests` (`FF02_*`) |
| **FF-03** | Isolation of the Application layer and CQRS handler encapsulation | `TaxPayingPlatform.ClientPaymentAndQrCode.Application` (`Abstractions.Messaging`, `Features.TaxPaymentInstructions.Commands`, `Features.TaxPaymentInstructions.Queries`, `DTOs`, `Repositories`, `Ports`) | 1. No type in `TaxPayingPlatform.ClientPaymentAndQrCode.Application.*` may depend on `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure`, `TaxPayingPlatform.ClientPaymentAndQrCode.Presentation`, `Microsoft.EntityFrameworkCore`, or `Microsoft.AspNetCore`.<br>2. Every class in `TaxPayingPlatform.ClientPaymentAndQrCode.Application` whose name ends with `CommandHandler` or `QueryHandler` (`CreateTaxPaymentInstructionCommandHandler`, `GenerateBankingPaymentQrCodeCommandHandler`, `InitiateBankTransferViaQrCodeCommandHandler`, `ConfirmTaxPaymentCompletionCommandHandler`, `MarkTaxObligationAsOverdueCommandHandler`, `DeleteTaxPaymentInstructionCommandHandler`, `GetAllTaxPaymentInstructionsQueryHandler`, `GetTaxPaymentInstructionByIdQueryHandler`, `GetTaxPaymentInstructionsByClientIdQueryHandler`) MUST be `internal sealed` (`NotBePublic().And().BeSealed()`). | Stops `TaxPaymentInstructionsController` from injecting `SqlTaxPaymentInstructionRepository` or `ClientPaymentDbContext` directly, stops Application handlers from leaking EF Core queries, and prevents external callers from coupling directly to concrete handler implementations instead of `ICommandHandler<,>` / `IQueryHandler<,>` abstractions. | `NetArchTest.Rules` in `CleanArchitectureGuardTests` (`FF03_*`) |
| **FF-04** | Tightness of the Anti-Corruption Layer (ACL) and Infrastructure boundary (Lab 3) | `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl` and `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Persistence` | 1. All types in `TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.Acl` — specifically foreign gateway DTOs (`PRZELEW_QR_REQ_DTO`, `PRZELEW_QR_ODP_DTO`, `POTW_ZUS_ODP_DTO`), `PolishBankingModelTranslator`, `PolishBankingHttpAdapter`, and `PolishBankingQrAcl` — MUST be `internal sealed`.<br>2. All persistence implementation classes (`ClientPaymentDbContext`, `TaxPaymentInstructionConfiguration`, `SqlTaxPaymentInstructionRepository`, `PaymentDataSeeder`) MUST be `internal sealed` (only `DependencyInjection` and `IPaymentDataSeeder` remain `public`).<br>3. Zero types in `*.Domain` or `*.Application` (including `IPolishBankingQrGatewayPort` in `Application.Ports`, `BankTransferDispatchRef`, `BankTransferReceiptConfirmation`, and `TaxPaymentInstructionDto`) may reference `*.Infrastructure.Acl`, any type ending with `_DTO`, or raw external bank codes (`KOD_BL`, `NRB_MIKRO`, `KWOTA_PLN`, `DATA_TERM`). | Stops legacy Polish banking gateway schemas (`PRZELEW_QR_REQ_DTO`, `PRZELEW_QR_ODP_DTO`, `POTW_ZUS_ODP_DTO`) and numeric error codes (`KOD_BL = -11, -22, -33`) from leaking into `IPolishBankingQrGatewayPort`, CQRS handlers, or REST controllers. | `NetArchTest.Rules` + `System.Reflection` in `CleanArchitectureGuardTests` (`FF04_*`) |
| **FF-05** | Autonomy and isolation between microservices in code and in the database | All projects in `TaxPayingPlatform.slnx` under `src/Services/`: `TaxPayingPlatform.ClientPaymentAndQrCode.*`, `TaxPayingPlatform.TaxObligationManagement.*`, `TaxPayingPlatform.MultichannelNotification.*` | 1. **Code isolation (100% strict):** No type in `TaxPayingPlatform.ClientPaymentAndQrCode.*` may have any dependency on `TaxPayingPlatform.TaxObligationManagement.*` or `TaxPayingPlatform.MultichannelNotification.*` (and symmetrically, neither of those two services may reference each other or `TaxPayingPlatform.ClientPaymentAndQrCode.*` via `<ProjectReference>` or `using`).<br>2. **Shared Kernel exception policy (Lab 3):** If the two immutable Shared Kernel Value Objects (`TaxAmount` and `MicroAccountNumber`) are extracted, they MUST live exclusively in a dedicated, zero-dependency `TaxPayingPlatform.SharedKernel` project (zero aggregates, zero entities, zero `DomainException` base classes, zero external NuGet packages). Direct service-to-service references remain 100% forbidden.<br>3. **Database isolation:** Each microservice owns its dedicated schema (`client_payment.*`, `tax_obligation.*`, `multichannel_notification.*`). Count of cross-schema `FOREIGN KEY` constraints in `sys.foreign_keys` MUST equal `0`, and zero SQL queries or EF Core configurations may `JOIN` tables across microservice schemas. | Prevents turning the three microservices inside `TaxPayingPlatform.slnx` into a Distributed Monolith via shortcut `<ProjectReference>` entries (e.g., `MultichannelNotification` importing `TaxPaymentInstruction` directly) or cross-schema SQL `FOREIGN KEY` / `JOIN` queries between `client_payment.TaxPaymentInstructions` and `tax_obligation.*` / `multichannel_notification.*`. | `NetArchTest.Rules` (`FF05_*`) + CI SQL check against `sys.foreign_keys` |

**ANC Lab 5 Implementation Note for `FF-03`:** In the current repository state, all 9 `*CommandHandler` and `*QueryHandler` classes in `TaxPayingPlatform.ClientPaymentAndQrCode.Application` are declared `public sealed` and registered directly in `TaxPayingPlatform.ClientPaymentAndQrCode.Presentation/Program.cs`. When activating the `FF-03` handler visibility guard in `CleanArchitectureGuardTests.cs` during ANC Lab 5, add a `public static class DependencyInjection` (`AddApplication(this IServiceCollection services)`) inside `TaxPayingPlatform.ClientPaymentAndQrCode.Application`, change all 9 handlers from `public sealed` to `internal sealed`, and replace the manual handler registrations in `Program.cs` with `builder.Services.AddApplication()`.

---

## 3. Stage 2: Dynamic and Contract Fitness Functions (`FF-06` .. `FF-07`)

| ID | Protected boundary & 3-axis classification | Verifiable condition & measurable acceptance threshold (SLO) | Verification tool | When does it run & what happens on violation? |
| :--- | :--- | :--- | :--- | :--- |
| **FF-06** | HTTP network contract compliance with OpenAPI 3.1.0 (`docs/contracts/openapi-client-payment.yaml`)<br>**Type:** Atomic + Dynamic + Triggered | **100%** of requests and responses across all 5 endpoints under `/api/v1/tax-payment-instructions/*` (`createTaxPaymentInstruction`, `getTaxPaymentInstructionStatus`, `generateBankingPaymentQrCode`, `initiateBankTransferViaQrCode`, `confirmTaxPaymentCompletion`) MUST conform to `docs/contracts/openapi-client-payment.yaml`:<br>- Exact HTTP status codes (`200`, `201`, `400`, `404`, `409`, `422`, `503`),<br>- Required JSON fields & Value Object constraints (`minimum: 0.01`, `^[0-9]{26}$`, `^[A-Z]{3}$`, `^[A-Z0-9-]{2,16}$`, `minLength: 5`, `TaxPaymentStatus` enum),<br>- Required `Idempotency-Key` UUID header on all `POST` endpoints,<br>- RFC 9457 `application/problem+json` `ProblemDetails` envelope containing `errorCode` on all 4xx/5xx responses. | `Spectral` CLI (static YAML lint) + ASP.NET Core `WebApplicationFactory<Program>` contract tests (validating live JSON against OpenAPI 3.1 schemas) | Triggered on every Pull Request in CI before Docker image build. Any field drift, missing `errorCode`, or broken constraint fails the pipeline and blocks container publishing. |
| **FF-07** | Performance, reliability, and idempotency on the microservice network boundary<br>**Type:** Holistic + Dynamic + Continuous | For synchronous HTTP calls to `/api/v1/tax-payment-instructions/*` (including `MultichannelNotification` status polling and `TaxObligationManagement` / client lifecycle commands):<br>- End-to-end latency **`p95 < 400 ms`** (and `p99 < 800 ms`),<br>- HTTP `5xx` error rate **`< 0.5%`** over any 5-minute rolling window,<br>- **`0` duplicate** `TaxPaymentInstruction` records, **`0` duplicate** banking QR registrations (`IPolishBankingQrGatewayPort`), and **`0` duplicate** `BankTransferAttempt` entries when any `POST` request is replayed with the same `Idempotency-Key` header (returning the original response on identical payload or `409 Conflict` on mismatched payload). | `OpenTelemetry` + `Prometheus` SLO alert rules (production continuous monitoring) + `k6` load tests + xUnit/`WebApplicationFactory` idempotency retry tests | Continuously monitored in runtime environments and triggered in CI staging verification. Exceeding `p95 >= 400 ms` or `5xx >= 0.5%` fires an SLO alert and trips the Circuit Breaker (`503 Service Unavailable`); any duplicate record fails the CI release gate. |

---

## 4. Boundary Placement Diagram (`FF-01` .. `FF-07`)

```mermaid
flowchart TB
    subgraph CPQ["ClientPaymentAndQrCode Microservice (TaxPayingPlatform.ClientPaymentAndQrCode.*)"]
        direction TB
        PRES["Presentation Layer<br/>TaxPaymentInstructionsController (/api/v1/tax-payment-instructions)<br/>FF-03: not referenced by Application or Domain"]
        APP["Application Layer<br/>CQRS Handlers (9 *CommandHandler/*QueryHandler), ITaxPaymentInstructionRepository,<br/>Outbound Port: IPolishBankingQrGatewayPort<br/>FF-03: internal sealed handlers; zero Infrastructure/Presentation deps"]
        DOM["Domain Layer (Core)<br/>TaxPaymentInstruction, BankTransferAttempt, EncodedBankingQrCode, DomainException<br/>FF-01: ZERO EF Core, ASP.NET, HttpClient, Kafka deps<br/>FF-02: ZERO public set; protects INV-01..INV-06"]

        subgraph INFRA["Infrastructure Layer (internal sealed)"]
            direction LR
            PERS["Persistence<br/>ClientPaymentDbContext + SqlTaxPaymentInstructionRepository<br/>DB Schema: client_payment.*"]
            ACL["Anti-Corruption Layer (Infrastructure.Acl)<br/>PolishBankingQrAcl + PolishBankingModelTranslator + PolishBankingHttpAdapter<br/>FF-04: PRZELEW_QR_*_DTO and POTW_ZUS_ODP_DTO are internal sealed;<br/>zero leakage into Application or Domain"]
        end

        PRES --> APP
        APP --> DOM
        PERS --> APP
        ACL --> APP
    end

    EXT_BANK["External Upstream [U]<br/>Polish Mobile Banking Application<br/>(Legacy POST /api/legacy/zlecenie-qr)"]
    ACL -->|"Translated HTTP calls<br/>KOD_BL mapped to DomainExceptions"| EXT_BANK

    CONTRACT["Public Network Contract: OpenAPI 3.1.0<br/>docs/contracts/openapi-client-payment.yaml<br/>GET/POST /api/v1/tax-payment-instructions/* + Idempotency-Key<br/>FF-06: 100% JSON Schema and ProblemDetails compliance in CI<br/>FF-07: SLO p95 &lt; 400 ms, 5xx &lt; 0.5%, 0 duplicates"]

    subgraph MCN["MultichannelNotification Microservice (TaxPayingPlatform.MultichannelNotification.*)"]
        direction TB
        MCN_ADAPT["Infrastructure HTTP Adapter (Tolerant Reader)<br/>HttpClientPaymentStatusAdapter<br/>Minimal local DTO; ignores unknown fields; safe Status fallback"]
        MCN_DOM["Domain &amp; Persistence<br/>TaxNotification, NotificationPreferences<br/>DB Schema: multichannel_notification.*"]
        MCN_ADAPT --> MCN_DOM
    end

    subgraph TOM["TaxObligationManagement Microservice (TaxPayingPlatform.TaxObligationManagement.*)"]
        TOM_CORE["MonthlyTaxSettlement, ClientTaxProfile, AccountantAccount<br/>DB Schema: tax_obligation.*"]
    end

    MCN_ADAPT -->|"ALLOWED (FF-05, FF-06, FF-07)<br/>HTTP GET via OpenAPI 3.1 Contract"| CONTRACT
    TOM_CORE -->|"ALLOWED (FF-05, FF-06, FF-07)<br/>HTTP POST / Published Events"| CONTRACT
    CONTRACT --> PRES

    CPQ -. "FORBIDDEN (FF-05)<br/>Zero ProjectReference / namespace imports<br/>Zero cross-schema FK or SQL JOIN (sys.foreign_keys = 0)" .-x MCN
    CPQ -. "FORBIDDEN (FF-05)<br/>Zero ProjectReference / namespace imports<br/>(Optional TaxPayingPlatform.SharedKernel for TaxAmount &amp; MicroAccountNumber only)" .-x TOM
```

---

## 5. Ready-for-CI Verification Blueprints (ANC Lab 5 / `CleanArchitectureGuardTests`)

### 5.1 `NetArchTest.Rules` xUnit Guards (`CleanArchitectureGuardTests.cs`)

An AI agent in ANC Lab 5 can directly extend `tests/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests/Architecture/CleanArchitectureGuardTests.cs` with the exact predicates below:

```csharp
using System.Reflection;
using System.Runtime.CompilerServices;
using NetArchTest.Rules;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using Xunit;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests.Architecture;

public sealed class CleanArchitectureGuardTests
{
    private static readonly Assembly DomainAssembly = typeof(TaxPaymentInstruction).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(TaxPaymentInstructionDto).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(DependencyInjection).Assembly;

    // FF-01: Technology purity of the Domain layer
    [Fact]
    public void FF01_Domain_Should_Not_Depend_On_Outer_Layers_Or_Infrastructure_Frameworks()
    {
        TestResult result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.ClientPaymentAndQrCode.Application",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Presentation",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "System.Net.Http",
                "Confluent.Kafka",
                "System.ComponentModel.DataAnnotations.Schema",
                "System.Text.Json")
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-01 violated! Forbidden dependencies in Domain: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-02: Encapsulation of INV-01..INV-06 (no public mutable setters, sealed DomainExceptions)
    [Fact]
    public void FF02_Domain_Types_Should_Not_Have_Public_Mutable_Setters()
    {
        var offendingProperties = DomainAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !t.IsSubclassOf(typeof(Exception)))
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.SetMethod is not null
                        && p.SetMethod.IsPublic
                        && !p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)))
            .Select(p => $"{p.DeclaringType?.Name}.{p.Name}")
            .ToList();

        Assert.True(offendingProperties.Count == 0,
            $"FF-02 violated! Public mutable setters found: {string.Join(", ", offendingProperties)}");
    }

    [Fact]
    public void FF02_Domain_Exceptions_Should_Inherit_From_DomainException_And_Be_Sealed()
    {
        TestResult result = Types.InAssembly(DomainAssembly)
            .That().ResideInNamespaceMatching(@"\.Domain\.Exceptions")
            .And().AreNotAbstract()
            .Should().Inherit(typeof(DomainException))
            .And().BeSealed()
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-02 violated! Invalid DomainException classes: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-03: Application layer isolation + CQRS handler encapsulation
    [Fact]
    public void FF03_Application_Should_Not_Depend_On_Infrastructure_Presentation_Or_Frameworks()
    {
        TestResult result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Presentation",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-03 violated! Application layer dependency violation: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void FF03_Application_Cqrs_Handlers_Should_Be_Internal_Sealed()
    {
        TestResult result = Types.InAssembly(ApplicationAssembly)
            .That().HaveNameEndingWith("CommandHandler")
            .Or().HaveNameEndingWith("QueryHandler")
            .Should().NotBePublic()
            .And().BeSealed()
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-03 violated! CQRS handlers must be internal sealed: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-04: Anti-Corruption Layer and Infrastructure encapsulation
    [Fact]
    public void FF04_Infrastructure_Acl_And_Persistence_Types_Should_Be_Internal_Sealed()
    {
        TestResult result = Types.InAssembly(InfrastructureAssembly)
            .That().ResideInNamespaceMatching(@"\.Infrastructure\.Acl")
            .Or().HaveNameEndingWith("Repository")
            .Or().HaveNameEndingWith("DbContext")
            .Should().NotBePublic()
            .And().BeSealed()
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-04 violated! Infrastructure/ACL types must be internal sealed: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    [Fact]
    public void FF04_Domain_And_Application_Should_Not_Leak_Foreign_Acl_Dtos()
    {
        var leakedTypes = new[] { DomainAssembly, ApplicationAssembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Name.EndsWith("_DTO", StringComparison.Ordinal)
                        || (t.Namespace?.Contains(".Infrastructure.Acl", StringComparison.Ordinal) ?? false))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(leakedTypes.Count == 0,
            $"FF-04 violated! Foreign ACL DTOs leaked into Domain/Application: {string.Join(", ", leakedTypes)}");
    }

    // FF-05: Strict isolation between microservices in TaxPayingPlatform.slnx
    [Fact]
    public void FF05_ClientPaymentAndQrCode_Should_Not_Reference_Other_Microservices_Directly()
    {
        TestResult result = Types.InAssemblies(new[] { DomainAssembly, ApplicationAssembly, InfrastructureAssembly })
            .That().ResideInNamespaceStartingWith("TaxPayingPlatform.ClientPaymentAndQrCode")
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.TaxObligationManagement",
                "TaxPayingPlatform.MultichannelNotification")
            .GetResult();

        Assert.True(result.IsSuccessful,
            $"FF-05 violated! Cross-microservice reference detected: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }
}
```

### 5.2 SQL Database Schema Isolation Check (`FF-05` CI Migration Gate)

Run against the SQL Server instance after EF Core migrations; the query MUST return **`0` rows** (any row fails CI):

```sql
SELECT
    fk.name AS ForeignKeyName,
    SCHEMA_NAME(tp.schema_id) + '.' + tp.name AS ParentTable,
    SCHEMA_NAME(tr.schema_id) + '.' + tr.name AS ReferencedTable
FROM sys.foreign_keys AS fk
INNER JOIN sys.tables AS tp ON fk.parent_object_id = tp.object_id
INNER JOIN sys.tables AS tr ON fk.referenced_object_id = tr.object_id
WHERE SCHEMA_NAME(tp.schema_id) <> SCHEMA_NAME(tr.schema_id)
  AND SCHEMA_NAME(tp.schema_id) IN ('client_payment', 'tax_obligation', 'multichannel_notification')
  AND SCHEMA_NAME(tr.schema_id) IN ('client_payment', 'tax_obligation', 'multichannel_notification');
```




## 6. OpenAPI Contract Versioning, Backward Compatibility & Tolerant Reader Policy (`TaxPayingPlatform.ClientPaymentAndQrCode`)

### 6.1 Versioning Strategy Selection

We enforce **URI Path Major Versioning** (`/api/v1/tax-payment-instructions/...`):

| Strategy | Example | Pros | Trade-offs | Decision in `TaxPayingPlatform` |
| :--- | :--- | :--- | :--- | :--- |
| **URI Path Versioning** | `POST /api/v1/tax-payment-instructions` -> `/api/v2/...` | Immediately visible in logs, OpenTelemetry/Jaeger traces, reverse proxies, and `openapi-client-payment.yaml`. Trivial ASP.NET Core routing. | New URI for a breaking major revision. | **Adopted (Standard).** Minor backward-compatible releases (`1.1.0`, `1.2.0` in `info.version`) remain on `/api/v1/`. |
| **Header / Media Type Versioning** | `Api-Version: 2.0` / `Accept: application/vnd.taxpaying.v2+json` | Keeps resource URIs unchanged. | Harder to debug in curl/browsers; requires header-based gateway routing. | Not chosen for internal microservice contracts. |
| **Query String Versioning** | `?api-version=2.0` | Easy to invoke in browsers. | Pollutes HTTP cache keys and mixes contract version with filter params. | Not chosen. |

### 6.2 Safe (Non-Breaking) vs. Breaking Changes Matrix

Golden rule of Backward Compatibility: *a newly deployed `ClientPaymentAndQrCode` container must serve an already-deployed `MultichannelNotification` or `TaxObligationManagement` consumer with zero errors.*

| Change in `docs/contracts/openapi-client-payment.yaml` | Classification | Impact on Existing Consumers (`MultichannelNotification`, `TaxObligationManagement`) | Rule for `/api/v1/` |
| :--- | :--- | :--- | :--- |
| Adding an optional request field with a default value (e.g., `taxFormPeriod?: string` defaulting to current month on `CreateTaxPaymentInstructionRequest`) | **Safe (Non-Breaking)** | Older consumers omit the field; server applies the default. | Allowed directly in `/api/v1/` (bump `info.version` to `1.1.0`). |
| Adding a new response property (e.g., `bankReferenceNumber` on `TaxPaymentInstructionDto`) | **Safe (Non-Breaking)** | Consumers using Tolerant Reader ignore unknown JSON properties. | Allowed directly in `/api/v1/`. |
| Adding a new endpoint (e.g., `POST /api/v1/tax-payment-instructions/{instructionId}/overdue-markings`) | **Safe (Non-Breaking)** | Existing consumers do not call the new route. | Allowed directly in `/api/v1/`. |
| Relaxing input constraints (e.g., increasing `receiptReference` `maxLength` from `100` to `200`) | **Safe (Non-Breaking)** | All previously valid payloads remain valid. | Allowed directly in `/api/v1/`. |
| Renaming or changing the type of a field (`obligationAmount` -> `grossAmount`, or `obligationAmount: 1450.75` -> `"1450.75 PLN"`) | **Breaking** | Old clients fail with `400 Bad Request` or deserialization errors. | **Forbidden in `/api/v1/`.** Requires `/api/v2/` via Expand–Contract. |
| Removing a response field (e.g., removing `paymentReceiptReference` or `paymentDeadline`) | **Breaking** | `MultichannelNotification` loses deadline data and crashes. | **Forbidden in `/api/v1/`.** |
| Adding a new `required` request field or header without a default | **Breaking** | 100% of calls from older consumers fail with `400 Bad Request`. | **Forbidden in `/api/v1/`.** Must be optional with a default in `v1`. |
| Tightening input validation (e.g., changing `obligationAmount.minimum` from `0.01` to `10.00` or `receiptReference.minLength` from `5` to `12`) | **Breaking** | Previously valid tax obligations/receipts suddenly fail with `400`/`422`. | **Forbidden in `/api/v1/`.** |
| Extending `TaxPaymentStatus` enum with a new state (e.g., `PartiallyPaid`) | **Conditionally Breaking** | Strict C# enum deserializers throw `JsonException` on unknown enum names. | Allowed only when consumers obey Tolerant Reader (`string? Status` + fallback branch). |

### 6.3 Expand -> Migrate & Sunset -> Contract Lifecycle (Breaking Changes)

When a breaking change (such as restructuring `TaxPaymentInstruction` for split-payment VAT baskets) becomes unavoidable, `/api/v1/` is **never** mutated in place:

1. **Phase 1 — EXPAND:** Deploy `ClientPaymentAndQrCode` serving **both** `/api/v1/tax-payment-instructions/*` and `/api/v2/tax-payment-instructions/*` in parallel (backed by `docs/contracts/openapi-client-payment-v2.yaml`). Existing consumers continue running uninterrupted on `v1`.
2. **Phase 2 — MIGRATE & SUNSET:** Mark `/api/v1/` operations `deprecated: true` in OpenAPI and emit RFC 8594 sunset headers on every `v1` response while `MultichannelNotification` and `TaxObligationManagement` migrate independently:
   ```http
   HTTP/1.1 200 OK
   Content-Type: application/json
   Deprecation: true
   Sunset: Wed, 30 Jun 2027 23:59:59 GMT
   Link: <https://taxpayingplatform.local/docs/contracts/openapi-client-payment-v2.yaml>; rel="successor-version"
   ```
3. **Phase 3 — CONTRACT:** Remove `/api/v1/` endpoints and legacy v1 DTOs **only** after Prometheus / OpenTelemetry metrics confirm `0` requests to `/api/v1/` for **at least 14 consecutive days**.

### 6.4 Postel's Law & Tolerant Reader Rules (`TaxPayingPlatform.MultichannelNotification`)

- **Conservative Server (`ClientPaymentAndQrCode`):** Request schemas declare `additionalProperties: false` to catch client typos at the API boundary.
- **Liberal Consumer (`MultichannelNotification.Infrastructure`):**
  1. Never reference `TaxPayingPlatform.ClientPaymentAndQrCode.Application` or share DTO DLLs (`FF-05`).
  2. Ignore unknown JSON response fields (default `System.Text.Json` behavior; never enable `JsonUnmappedMemberHandling.Disallow` on response DTOs).
  3. Define a minimal `internal sealed record` containing only the subset of fields needed for notification dispatch, reading `Status` as `string?` and mapping unknown states safely:

```csharp
namespace TaxPayingPlatform.MultichannelNotification.Infrastructure.Clients;

// Tolerant Reader: extracts only fields needed to schedule deadline reminders.
// New v1.1+ fields (e.g., bankReferenceNumber, encodedQrCode metadata) are silently ignored.
internal sealed record ClientPaymentStatusResponseDto(
    Guid InstructionId,
    Guid ClientId,
    DateTimeOffset PaymentDeadline,
    string? Status);

internal enum ReminderPaymentState
{
    PendingOrInProgress,
    Paid,
    Overdue,
    UnknownOrPending
}

internal static class ClientPaymentStatusMapper
{
    public static ReminderPaymentState MapStatus(string? rawStatus) => rawStatus switch
    {
        "Pending" or "QrCodeGenerated" or "QrCodeDisplayed" or "TransferInitiated" => ReminderPaymentState.PendingOrInProgress,
        "Paid" => ReminderPaymentState.Paid,
        "Overdue" => ReminderPaymentState.Overdue,
        _ => ReminderPaymentState.UnknownOrPending // Safe fallback for future enum additions
    };
}
```

### 6.5 Live Contract Verification Scenarios (Before Implementation)

#### Scenario A — Happy Path: Confirming Tax Payment Completion (`200 OK`)

```http
POST /api/v1/tax-payment-instructions/7c9e6679-7425-40de-944b-e07fc1f90ae7/payment-confirmations HTTP/1.1
Host: taxpaying-client-payment-api:8080
Content-Type: application/json
Idempotency-Key: 550e8400-e29b-41d4-a716-446655440000

{
  "receiptReference": "RECEIPT-ZUS-2026-9981",
  "confirmedAt": "2026-12-10T14:25:00Z"
}
```

Expected response (`200 OK`, `application/json`):

```json
{
  "instructionId": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "clientId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "monthlyTaxSettlementId": "8d7c6b5a-4f3e-4210-9a8b-7c6d5e4f3a2b",
  "obligationAmount": 1450.75,
  "currency": "PLN",
  "microAccountNumber": "12345678901234567890123456",
  "taxAuthorityCode": "US-VAT7",
  "paymentDeadline": "2026-12-25T23:59:59Z",
  "status": "Paid",
  "isQrCodeDisplayed": true,
  "encodedQrCode": {
    "microAccountNumber": "12345678901234567890123456",
    "amount": 1450.75,
    "currency": "PLN",
    "taxAuthorityCode": "US-VAT7",
    "payload": "||PL|12345678901234567890123456|145075|US-VAT7|||",
    "generatedAt": "2026-12-01T10:15:00Z"
  },
  "transferAttempts": [
    {
      "attemptId": "9a1b2c3d-4e5f-6789-abcd-ef0123456789",
      "bankingApplicationName": "mBank Mobile",
      "initiatedAt": "2026-12-10T14:20:00Z",
      "isConfirmed": true
    }
  ],
  "paymentReceiptReference": "RECEIPT-ZUS-2026-9981",
  "confirmedAt": "2026-12-10T14:25:00Z"
}
```

#### Scenario B — Rejecting Invalid Value Objects at Contract Edge (`400 Bad Request`)

Client submits `obligationAmount: -50.00`, `currency: "pln"` (lowercase), and a 12-digit `microAccountNumber` to `POST /api/v1/tax-payment-instructions`:

```json
{
  "type": "https://taxpayingplatform.local/errors/payment_instruction.validation_failed",
  "title": "Contract input data validation error",
  "status": 400,
  "detail": "The field 'obligationAmount' must be >= 0.01; 'currency' must match ^[A-Z]{3}$; 'microAccountNumber' must match ^[0-9]{26}$.",
  "instance": "/api/v1/tax-payment-instructions",
  "errorCode": "payment_instruction.validation_failed"
}
```

#### Scenario C — Domain Invariant Violation (`422 Unprocessable Entity`, INV-02)

Client invokes `POST /api/v1/tax-payment-instructions/7c9e6679-7425-40de-944b-e07fc1f90ae7/bank-transfers` with `initiatedAt` after `paymentDeadline`:

```json
{
  "type": "https://taxpayingplatform.local/errors/payment_instruction.deadline_expired",
  "title": "Tax payment deadline expired",
  "status": 422,
  "detail": "Tax payment deadline (2026-12-25T23:59:59+00:00) expired before confirmation attempt at (2026-12-26T09:00:00+00:00).",
  "instance": "/api/v1/tax-payment-instructions/7c9e6679-7425-40de-944b-e07fc1f90ae7/bank-transfers",
  "errorCode": "payment_instruction.deadline_expired"
}
```


### 6.6 Contract - first migration note

Because this specification follows Contract-First, docs/contracts/openapi-client-payment.yaml is the authoritative target when evolving TaxPaymentInstructionsController.cs and TaxPaymentInstructionDto.cs

| Contract Aspect | Current C# Implementation | OpenAPI 3.1.0 `v1` Target (ANC Lab 6 Upgrade) |
| --- | --- | --- |
| Base Route & Versioning | `[Route("api/tax-payment-instructions")]` (unversioned) | `[Route("api/v1/tax-payment-instructions")]` (major version in URI path) |
| Sub-resource Naming | Verb paths: `{instructionId}/qr-code`, `{instructionId}/initiate-transfer`, `{instructionId}/confirm-payment` | Plural noun intention resources: `{instructionId}/qr-codes`, `{instructionId}/bank-transfers`, `{instructionId}/payment-confirmations` |
| `TaxAmount.Currency` | Not yet carried on `CreateTaxPaymentInstructionRequest`, `TaxPaymentInstructionDto`, or `EncodedBankingQrCodeDto` (defaults implicitly to PLN) | Explicit `currency` (`pattern: '^[A-Z]{3}$'`, e.g., `"PLN"`) aligned with Lab 2 `TaxAmount` Value Object |
| Idempotency | No `Idempotency-Key` header check on `POST` endpoints | Required `Idempotency-Key` (`format: uuid`) header on all `POST` endpoints with `409 Conflict` on payload mismatch |
| Error Responses | Anonymous JSON `{ code, message }` (`application/json`) | Standard RFC 9457 `ProblemDetails` (`application/problem+json`) with `type`, `title`, `status`, `detail`, `instance`, and `errorCode` (`DomainException.Code`) |