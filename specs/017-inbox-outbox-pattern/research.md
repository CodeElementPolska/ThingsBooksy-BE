# Research — 017 Reliable integration events

All owner decisions are closed (DEC-1..DEC-7, `runs/017-inbox-outbox-pattern/discovery/decisions.jsonl`). This file records the technical choices that follow from them, together with the facts behind each choice (F-n, `discovery/facts.jsonl`).

## R1 — Atomic write of change + event (DEC-2)

- **Decision**: `IMessageBroker.PublishAsync` adds an outbox row to the **publishing module's scoped DbContext**. It does not open a new scope and does not call its own `SaveChanges`. `TransactionalCommandHandlerDecorator` wraps every module command handler: begin transaction → handler → final `SaveChanges` (which also persists the outbox rows) → commit. The decorators must be registered **after** `module.Register(...)`, and a decorator must also exist for `ICommandHandler<TCommand, TResult>`.
- **Rationale**: F-2 (4),(5): today the decorators are registered before the modules add their handlers, so they wrap nothing, and the two-type-parameter handlers are never matched. F-0 BLOCKED_BY (b): `OutboxBroker` saves in its own scope. Fixing both makes the 9 publish sites atomic without editing them (F-2 (1)).
- **Publishing module resolution**: the outbox for a message is the outbox of the module whose command is being handled. This is the module name of the **command** type (namespace contains `Modules`), carried as ambient state for the scope by the transactional decorator. It is not the module name of the **event** type: events live in `Shared.Abstractions`, so `GetModuleName()` returns an empty string for them (F-0 BLOCKED_BY (a)).
- **Alternatives**: a global `SaveChanges` per request (DEC-7 of story 015) was rejected by the owner in DEC-2. Keeping a separate outbox save is not atomic.

## R2 — Delivery, retry and park (DEC-6)

- **Decision**: `OutboxProcessor` polls each module's outbox every 1 s, taking rows with no completion time, oldest first. For each row it resolves the **receiving modules**, meaning the modules that registered an `IEventHandler<T>` for the type. For each receiver it delivers through that module's inbox:
  - The inbox row is keyed by message id in the receiver's schema. It holds attempts, last error, next-attempt time, processed time and failed (parked) time.
  - If the row is processed or parked, or not yet due, the receiver is skipped.
  - Otherwise the handler runs inside one transaction of the **receiving** module's DbContext, together with setting `ProcessedAt`. The effect and the "processed" mark commit together.
  - On an exception the transaction rolls back, and a separate short transaction increments attempts, stores the error text and sets the next attempt time (+1, 2, 4, 8 s). On the 5th failure it sets the failed time instead and writes the AC-6 Error log entry.
  - The outbox row is completed (its existing `SentAt` column is reused as "completed at") when every receiver is processed or parked.
  - Rows that are not due are skipped, never awaited, so one failing event does not hold back others (AC-7).
- **Rationale**: F-1 (5) and F-0 RISK: today a row is marked sent as soon as it is written to the in-memory channel, the inbox has no attempts, and there is no retry. The in-memory channel (`AsyncDispatcherJob`) drops a failing message after logging it (F-3). With delivery state in the receiver's inbox, retry and park are per receiver, as AC-5/AC-7 require.
- **Numbers**: MaxAttempts = 5 and back-off = 1, 2, 4, 8 s live in `OutboxOptions` and in `appsettings.json`. The poll interval stays at 1 s, so the normal delivery time is about 1-2 s, well inside the 10 s window of AC-9/AC-12.
- **Cleanup**: processed rows older than the cleanup interval are deleted as today. Parked inbox rows, and outbox rows with a parked receiver, are never deleted (ASM-17).
- **Alternatives**: retrying in the outbox row (one counter for all receivers) was rejected: a single failing receiver would block or re-run the healthy ones. A separate dead-letter table was rejected as unneeded, because the parked state lives in the inbox row.

## R3 — Generic read model on jsonb (DEC-4, DEC-5)

- **Decision**: an abstract generic `ReadModel<TData>` in `Shared.Infrastructure` holds `Id` (Guid), `Version` (long) and `Data` (TData, stored as jsonb) with protected setters, a protected constructor and the shared rule `Apply(IReadModelEvent<TData>)`, which changes nothing when `event.Version <= Version`. Each module declares its copy as an `internal sealed` subclass (`UserReadModel : ReadModel<UserData>` in ManagementGroups, `GroupReadModel : ReadModel<GroupState>` in Resources) with a private constructor and its own `internal static Upsert(TEvent)`. This keeps constitution IX literally: read models in the module, `internal static Upsert(TEvent)`, no public factory in Shared. It also keeps the owner's shape (DEC-4): every copy *is* a `ReadModel<T>`. The new classes replace the old ones of the same name at the end of phase B, so during the story they live in a separate namespace or with a temporary name chosen in the skeleton.
  - `IReadModelEvent<TData>` lives in `Shared.Abstractions` and exposes `ReadModelId`, `Version` and `Data`.
  - The TData records are the event content. They live next to the events in `Shared.Abstractions`: `UserData { Email }` and `GroupState { OwnerId, MemberIds, Deleted }`. This keeps constitution IV: no module-specific types in event bodies.
- **Mapping**: each module maps its `ReadModel<TData>` in its own `IEntityTypeConfiguration` (one table per TData) and stores `Data` as one jsonb column. The preferred technique is EF Core 10 complex-type JSON mapping (`ComplexProperty(x => x.Data, b => b.ToJson())`); the fallback is an owned type with `ToJson()`. The delivery phase verifies the chosen technique against `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.0-rc.2 (F-8 (1),(2): there is no jsonb mapping in the repo yet). Either technique stores one jsonb column; the choice does not change the data shape.
- **Queries**: Resources loads the single group copy by primary key and checks `OwnerId` / `MemberIds` in memory (ASM-16), so no JSON array query translation is needed. ManagementGroups looks up users by e-mail through the JSON property (`Data.Email`). Uniqueness of the e-mail is a unique **expression index** on `("Data"->>'Email')`, created with raw SQL in the migration, because EF cannot model it. The developer must keep that SQL when the migration is regenerated.
- **Alternatives**: typed columns (rejected by DEC-4); `ReadModel<TKey, TData>` (rejected by DEC-5).

## R4 — Group version and snapshot (DEC-3, DEC-5)

- **Decision**: `ManagementGroup.Version` (long). Create sets it to 1. `AddMember`, `RemoveMember` and `Delete` raise it by one inside the domain method. The add, remove and delete data providers load the group with a row lock (`SELECT … FOR UPDATE` through `FromSql`, inside the UoW transaction of R1). Every group event carries `GroupId`, `Version` and the `GroupState` after the change. `GroupMemberAdded`/`Removed` keep `UserId` (ASM-15).
- **Rationale**: F-10 (4): there is no concurrency guard today. The lock serialises the membership changes of one group, so versions are unique and every snapshot is consistent (ASM-14). The owner is not a member row (F-10 (1)), so `GroupState.OwnerId` is separate from `MemberIds`.
- **Restore**: raises the version and publishes `GroupRestored` (DEC-15, 2026-12-20; replaces ASM-8). **Update**: publishes nothing and does not raise the version.

## R5 — Configuration (AC-10)

- `outbox.enabled = true` in `appsettings.json`. The Development and Docker files inherit it, and compose sets only the environment name (ASM-4). The integration-test factory sets it explicitly to `true`. An acceptance test asserts that every shipped `appsettings*.json` resolves to enabled.

## R6 — Test seams (ASM-18)

- **Restart (AC-1)**: the first host uses `outbox:startDelay` set far in the future, so nothing is delivered. Commit the change, dispose the host, start a second host on the same database with default options, and wait for the effect. This uses an existing option (F-1 (1)), so no production switch is added.
- **Failure injection (AC-3/5/7)**: a test-only decorator around one receiving `IEventHandler<T>`, registered through `ConfigureTestServices`, that throws N times or always.
- **Log capture (AC-6)**: a test Serilog sink. If the logging setup cannot accept a sink from the test host, the phase-A behaviour adds the smallest seam needed (for example, reading sinks from services). The delivery phase confirms how.
- **Waiting**: one shared wait helper with a timeout of at least 12 s, so the 10 s window plus polling fits. It replaces the per-class copies (F-9 (2)).
- **Back-off in tests**: the AC-5 test may lower the back-off through configuration on its own host to keep the run short. The count of 5 attempts stays.
