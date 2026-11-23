# AGENTS.md – Architectural Constitution and Workflow Rules for AI Agents

## 1. Map of Architectural Documentation (Single Source of Truth)
Before generating or modifying any code, always read the design specifications:
- `docs/architecture/aggregates-and-invariants.md` – Ubiquitous Language glossary, Value Objects (`EncodedBankingQrCode`, `TaxAmount`, `MicroAccountNumber`, `NotificationPreferences`), strongly-typed IDs, and validation rules.
- `docs/architecture/stateDiagram-TaxPaymentInstruction.md` – lifecycle state machine for `TaxPaymentInstruction`, allowed state transitions, forbidden operations, delete preconditions, and Given-When-Then scenarios.
- `docs/architecture/context-map.md` – Bounded Contexts map and Anti-Corruption Layer (ACL) port contract and mapping table (once added from Architecture Lab 3).

NEVER invent new names for domain classes, exceptions, or Value Objects when they are already defined in `docs/architecture/`.

## 2. Build and Verification Commands (.NET 10.0)
After every code change, verify the entire solution from the repository root:
- Restore and build: `dotnet build`
- Build without restore: `dotnet build --no-restore`
- Run all unit and architecture tests: `dotnet test --no-build`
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

## 7. Unit Testing Rules (xUnit)
- Follow `Arrange – Act – Assert` (AAA) and naming `Method_WhenCondition_ShouldExpectedResult`.
- Assert exact `DomainException` types, their `Code`, and unchanged aggregate state on failure.
- NEVER write tautological tests (asserting return values configured on a mock of the system under test).