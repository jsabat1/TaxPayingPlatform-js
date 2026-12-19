# AGENTS.md – Architectural Constitution and Workflow Rules for AI Agents

## 1. Map of Architectural Documentation (Single Source of Truth)
Before generating or modifying any code, always read the design specifications:
- `docs/architecture/aggregates-and-invariants.md` – Ubiquitous Language glossary, Value Objects (`EncodedBankingQrCode`, `TaxAmount`, `MicroAccountNumber`, `NotificationPreferences`), strongly-typed IDs, and validation rules.
- `docs/architecture/stateDiagram-TaxPaymentInstruction.md` – lifecycle state machine for `TaxPaymentInstruction`, allowed state transitions, forbidden operations, delete preconditions, and Given-When-Then scenarios.
- `docs/architecture/context-map.md` – Bounded Contexts map and Anti-Corruption Layer (ACL) port contract and mapping table.
- `docs/architecture/fitness-functions.md` – Architectural Fitness Functions (`FF-01`..`FF-07`), `NetArchTest.Rules` guard predicates, database schema isolation (`sys.foreign_keys = 0`), and API versioning / Tolerant Reader policy.
- `docs/architecture/rest-and-error-catalog.md` – REST resource catalog, keyset pagination envelope, API style trade-offs, and `Idempotency-Key` execution architecture.
- `docs/architecture/resilience-policies.md` – 5-layer Polly resilience pipelines, two-level timeout budgets, Circuit Breaker flows, and `ShouldHandle` error classification.
- `docs/architecture/kafka-topology.md` – Apache Kafka (KRaft) topic topology, end-to-end event workflow diagram, consumer groups, `.dlq` error routing, strict C# integration event records, and sample JSON payloads.
- `docs/contracts/openapi-client-payment.yaml` – Authoritative OpenAPI 3.1.0 Contract-First specification (`/api/v1/tax-payment-instructions/*`) for `ClientPaymentAndQrCode` inter-service communication.

NEVER invent new names for domain classes, exceptions, or Value Objects when they are already defined in `docs/architecture/`.

## 2. Build and Verification Commands (.NET 10.0)
After every code change, verify the entire solution from the repository root:
- Restore and build: `dotnet build`
- Build without restore: `dotnet build --no-restore`
- Run fast unit and architecture tests (no Docker required): `dotnet test tests/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Tests tests/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests`
- Run containerized integration tests (requires Docker Desktop / Docker Engine): `dotnet test tests/ClientPaymentAndQrCode/TaxPayingPlatform.ClientPaymentAndQrCode.IntegrationTests`
- Run all unit, architecture, and integration tests: `dotnet test --no-build`
- Run architectural guard tests only: `dotnet test --filter "FullyQualifiedName~CleanArchitectureGuardTests"`

A task is considered complete ONLY when `dotnet test` reports `Failed: 0`.

## 3. Agent Workflow Protocol (Plan -> Red -> Green Loop)
Work in small, verifiable iterations rather than generating entire modules at once:
1. **Plan and Contract:** First propose CQRS commands/queries, outbound port interfaces (`.Application/Ports`), and domain exceptions (`.Domain/Exceptions`).
2. **RED Phase (TDD):** Write xUnit tests directly from Given-When-Then scenarios or mapping tables in `docs/architecture/*.md` and verify they fail for the expected reason.
3. **GREEN Phase:** Write minimal, clean production code to make the tests pass.
4. **Verification:** Run `dotnet test` and confirm all unit tests and `CleanArchitectureGuardTests` (`NetArchTest.Rules`) pass.

## 4. Layer Structure and Dependency Rule (Clean Architecture + CQRS)
Each Bounded Context under `src/Services/<Context>/` follows 4 layers (active implementation: `ClientPaymentAndQrCode`):
- `TaxPayingPlatform.<Context>.Domain` – Pure business core. ZERO external NuGet packages (no `Microsoft.EntityFrameworkCore*`, no ORM attributes) and ZERO references to other projects.
- `TaxPayingPlatform.<Context>.Application` – Lightweight CQRS contracts (`Abstractions/Messaging/`), Commands and Queries (`Features/`), DTOs (`DTOs/`), repository interfaces (`Repositories/I*Repository`), and outbound ports (`Ports/I*Port`). Depends ONLY on `.Domain`.
- `TaxPayingPlatform.<Context>.Infrastructure` – EF Core `ClientPaymentDbContext`, `IEntityTypeConfiguration<T>`, `Sql*Repository`, seeders, and Anti-Corruption Layer (`Acl/`). All implementation classes in `.Infrastructure` (except `DependencyInjection` and public interfaces such as `IPaymentDataSeeder`) MUST be `internal sealed`.
- `TaxPayingPlatform.<Context>.Presentation` – ASP.NET Core Web API controllers delegating directly to `ICommandHandler<,>` and `IQueryHandler<,>` handlers, request contracts, and `Program.cs`.

## 5. Domain Model Rules (.Domain)
- NEVER use public setters (`public ... { get; set; }`) in aggregates, entities, or Value Objects. Use `private set` or `{ get; }`.
- Store child collections in private fields (`private readonly List<T> _items = new();`) and expose them solely as `IReadOnlyCollection<T>`.
- Keep a parameterless `private` constructor on aggregates, entities, and owned Value Objects for EF Core materialization.
- NEVER place persistence attributes (`[Table]`, `[Key]`, `[Column]`, `[ForeignKey]`) inside `.Domain`.
- Signal all business invariant violations by throwing a `sealed` exception inheriting from `DomainException` with a `snake_case` `Code`.

## 6. CQRS, EF Core, and ACL Rules
- **Write Path (Commands):** Load aggregates via tracked repository methods (`GetByIdAsync` with `.Include(...)`, NEVER `.AsNoTracking()`), enforce invariants through aggregate methods, and persist with `SaveChangesAsync()`.
- **Read Path (Queries):** Fetch data using read-only repository methods (`GetByIdReadOnlyAsync`, `GetAllAsync`, `GetByClientIdAsync`) with `.AsNoTracking()` and project onto flat `*Dto` records.
- **Anti-Corruption Layer (`.Infrastructure/Acl`):** Place clean domain ports (`I*Port`) in `.Application/Ports/` using only domain types. Keep all foreign `*_DTO` structures, `*Translator` (using `CultureInfo.InvariantCulture`), `*Adapter`, and `*Acl` classes inside `.Infrastructure/Acl/` marked `internal sealed`.

## 7. Unit and Integration Testing Rules (xUnit & Testcontainers)
- **Domain & Application Unit Tests:**
  - Follow `Arrange – Act – Assert` (AAA) and naming `Method_WhenCondition_ShouldExpectedResult`.
  - Assert exact `DomainException` types, their `Code`, and unchanged aggregate state on failure.
  - NEVER write tautological tests (asserting return values configured on a mock of the system under test).
- **Containerized Integration Tests (`tests/<Context>/*.IntegrationTests`):**
  - **FORBIDDEN:** NEVER replace SQL Server or Redis with `UseInMemoryDatabase` (`Microsoft.EntityFrameworkCore.InMemory`) or inject `Mock<ITaxPaymentInstructionRepository>` / mocked repositories or handlers inside `WebApplicationFactory<Program>`.
  - **REQUIRED:** Boot real ephemeral Docker containers via **Testcontainers for .NET** (`MsSqlContainer` and `RedisContainer`, and `KafkaContainer` when testing messaging) using `ICollectionFixture<T>` + `IAsyncLifetime`, inject dynamic connection strings via `ConfigureAppConfiguration`, and execute real EF Core migrations (`MigrateAsync()`).
  - Assert raw JSON contract compliance (exact camelCase field names, `JsonValueKind.String` enum values, RFC 9457 `application/problem+json` with `errorCode`, `Idempotent-Replayed: true` header) rather than shallow `EnsureSuccessStatusCode()` checks.
  - Always generate unique `Guid.NewGuid()` identifiers per `[Fact]` so tests sharing a collection container remain isolated.

## 8. Architectural Fitness Functions (FF-01..FF-07) & API Contract Governance
- **FF-01 (Domain Purity):** `TaxPayingPlatform.ClientPaymentAndQrCode.Domain` must have ZERO references to `.Application`, `.Infrastructure`, `.Presentation`, `Microsoft.EntityFrameworkCore`, `Microsoft.AspNetCore`, `System.Net.Http`, `Confluent.Kafka`, `System.Text.Json`, or persistence attributes.
- **FF-02 (Invariant Encapsulation):** NEVER add `public set` to aggregates, entities, or Value Objects in `*.Domain`. Protect `INV-01`..`INV-06` via domain methods and throw `sealed` `DomainException` subclasses with `snake_case` `Code`.
- **FF-03 (Application & CQRS Encapsulation):** `*.Application` must not reference `*.Infrastructure`, `*.Presentation`, or EF Core. All `*CommandHandler` and `*QueryHandler` classes must be `internal sealed` (registered via `AddApplication()`).
- **FF-04 (ACL Tightness):** Keep all foreign banking DTOs (`PRZELEW_QR_REQ_DTO`, `PRZELEW_QR_ODP_DTO`, `POTW_ZUS_ODP_DTO`), `PolishBankingModelTranslator`, `PolishBankingHttpAdapter`, and `PolishBankingQrAcl` inside `*.Infrastructure.Acl` marked `internal sealed`. NEVER leak `_DTO` types or `KOD_BL` codes into `IPolishBankingQrGatewayPort` or `.Domain`.
- **FF-05 (Microservice Isolation):** NEVER add direct `<ProjectReference>` or namespace dependencies between `ClientPaymentAndQrCode`, `TaxObligationManagement`, and `MultichannelNotification`, and NEVER create cross-schema `FOREIGN KEY` constraints or SQL `JOIN`s across `client_payment.*`, `tax_obligation.*`, and `multichannel_notification.*`. If the Lab 3 Shared Kernel (`TaxAmount`, `MicroAccountNumber`) is extracted, place it exclusively in a dedicated, zero-dependency `TaxPayingPlatform.SharedKernel` project.
- **FF-06 & FF-07 (Contract-First, Versioning & SLOs):** Treat `docs/contracts/openapi-*.yaml` (specifically `docs/contracts/openapi-client-payment.yaml`) as the single, strict source of truth for all HTTP endpoints, routes (`/api/v1/tax-payment-instructions/*`), operation names, request/response DTO property names, nullability, and DataAnnotations validation constraints (`minimum`, `maximum`, `pattern`, `minLength`, `maxLength`).
  - ALWAYS register `JsonStringEnumConverter` in `Program.cs` so domain enums (e.g., `TaxPaymentStatus`) serialize as contract-defined strings (`"Pending"`, `"QrCodeGenerated"`, `"Paid"`), NEVER integers.
  - Enforce mandatory `Idempotency-Key` (UUID) header on all `POST` endpoints backed by persistent `client_payment.IdempotentRequests` with SHA-256 payload hashing: replay identical payloads with `Idempotent-Replayed: true`, and reject modified payloads under the same key with `409 Conflict` (`application/problem+json` + `errorCode: "payment_instruction.idempotency_conflict"`).
  - Return RFC 9457 `ProblemDetails` (`application/problem+json` + `errorCode`) on all 4xx/5xx error responses, expose OpenAPI (`/openapi/v1.json`) and Scalar UI (`/scalar/v1`), and uphold SLO targets (`p95 < 400 ms`, `5xx < 0.5%`, `0` duplicates).
  - Externalize all database, Redis, and Kafka connection strings and credentials through configuration and environment variables (commit `.env.example`, never `.env`, never hardcode secrets in C#).
- **Backward Compatibility & Tolerant Reader:** NEVER make in-place breaking changes to `/api/v1/` (use Expand -> Migrate/Sunset RFC 8594 -> Contract with `/api/v2/`). HTTP clients in downstream services (e.g., `MultichannelNotification`) must use private minimal DTOs, ignore unknown JSON response fields, and map `Status` with a safe default fallback branch.

## 9. Event-Driven Messaging & Apache Kafka Rules (`docs/architecture/kafka-topology.md`)
- **Single Source of Truth:** Treat `docs/architecture/kafka-topology.md` as authoritative for all topic names (`tax-obligation.settlement-events.v1`, `client-payment.instruction-events.v1`, and their `.dlq` topics), consumer `group.id` values (`taxpaying-client-payment-cg`, `taxpaying-multichannel-notification-cg`, `taxpaying-tax-obligation-cg`), C# integration event records, and JSON schemas.
- **Deterministic Partition Key (`Message.Key`):** ALWAYS set `Message<string, string>.Key` to the Aggregate Root ID (`MonthlyTaxSettlementId.ToString()` or `InstructionId.ToString()`). NEVER publish with `Key = null`, a random `EventId`, or low-cardinality fields. Configure producers with `Acks = Acks.All` and `EnableIdempotence = true`, and attach `event-type` and `correlation-id` headers.
- **Manual Offset Commit (At-Least-Once):** ALWAYS configure Kafka consumers with `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`, and `PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky`. Call `_consumer.Commit(result)` strictly AFTER `SaveChangesAsync()` succeeds in the service's local database.
- **Scoped DI Lifetime in `BackgroundService`:** NEVER inject scoped `DbContext` or repositories into a singleton Kafka `BackgroundService`. ALWAYS create a fresh `await using var scope = _scopeFactory.CreateAsyncScope();` per consumed message.
- **Poison Pill `.dlq` vs. Business Rejections:** On non-retriable deserialization/schema errors (`JsonException`, empty payload, or `Guid.Empty` ID), perform `0` retries, publish the exact unchanged raw payload + original key + all diagnostic headers (`x-original-topic`, `x-original-partition`, `x-original-offset`, `x-consumer-group`, `x-exception-type`, `x-exception-message`, `x-failed-at-utc`, `correlation-id`) to `<topic>.dlq` with `Acks = Acks.All`, and commit the main offset ONLY after the DLQ write is acknowledged. NEVER route normal business rejections (`QrCodeGenerationFailedException`, `TaxPaymentDeadlineExpiredException`) to `.dlq` — emit `QrCodeGenerationFailedIntegrationEvent` instead.
- **Layer Purity & Outbox Readiness:** Keep all `Confluent.Kafka` adapters, producers, and consumers `internal sealed` in `*.Infrastructure/Messaging/` behind Application ports (`FF-01`, `FF-04`, `FF-05` — zero `Confluent.Kafka` in `*.Domain` or `*.Application`, zero cross-service shared event assemblies). Once Transactional Outbox (`OutboxMessages`) is introduced in Lab 8/11, CQRS handlers MUST NEVER call `ProduceAsync` directly.