# Implementation Plan: Integration events between modules are never lost or processed twice

**Branch**: `017-inbox-outbox-pattern` | **Date**: 2026-10-09 | **Spec**: [spec.md](spec.md)
**Input**: `specs/017-inbox-outbox-pattern/spec.md`; decisions DEC-1..DEC-7, facts F-0..F-11 and assumptions ASM-1..ASM-19 in `runs/017-inbox-outbox-pattern/discovery/`.

## Summary

Make integration-event delivery reliable in the modular monolith. The publishing module writes events to its outbox inside the transaction of the change; this requires fixing the transactional decorator so that it wraps every module command handler (R1). A background worker delivers each stored event to every receiving module through that module's inbox, with 5 attempts (back-off 1/2/4/8 s), then parks the event with an Error log entry (R2). Event-fed copies move to a generic `ReadModel<TData>` (Id, Version, jsonb Data). Resources keeps one copy per group with the group's state, and the highest version wins (R3, R4). Access checks in Resources read that copy, so a removed member gets the never-member answers within 10 s. No HTTP contract change.

## Technical Context

**Language/Version**: C# 13 / .NET 10  
**Primary Dependencies**: ASP.NET Core 10 Minimal API, EF Core 10, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.0-rc.2, Scrutor (decorators), Serilog  
**Storage**: PostgreSQL 17 (tests: Testcontainers postgres:16-alpine), one schema per module, jsonb for read-model data  
**Testing**: xUnit integration tests (`{Module}.IntegrationTests`, WebApplicationFactory + Testcontainers + Respawn); unit tests in `{Module}.Tests.Unit` / a Shared unit-test project (to be created, CLAUDE.md testing policy)  
**Target Platform**: Linux container (Docker), single deployable  
**Project Type**: web service (modular monolith backend); no frontend change  
**Performance Goals**: normal delivery ≤ 2 s (1 s poll); delivery window and removal bound 10 s (DEC-6)  
**Constraints**: at-least-once, effect once, no out-of-order overwrite; no new endpoint; GUID v7; schema isolation; one migration per module per story  
**Scale/Scope**: 3 modules (Users, ManagementGroups, Resources) + Shared; 9 publish sites, 5 receiving handlers (F-2, F-3); development databases only

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Article | Status | Note |
|---|---|---|
| I Modular monolith | PASS | Events via `IMessageBroker`; no module references another module; shared machinery in `backend/src/Shared` |
| II Simplified DDD | PASS | Changes in `.Core` / `.Api`; no new layers |
| III Minimal API | PASS | No endpoint change |
| IV Events | PASS | Event contracts stay in `Shared.Abstractions`; TData records (`UserData`, `GroupState`) are defined there, no module-specific types in event bodies; receivers keep local read models |
| V Test-first | PASS | Acceptance tests (C2) after the skeleton and migration, red-first; `[Trait("AC", …)]` on every test; unit tests for `ReadModel.Apply`, back-off and version raising |
| VI Persistence | PASS | `HasDefaultSchema` unchanged; one migration per module (Users, ManagementGroups, Resources), written by the developer; the e-mail expression index is raw SQL inside that migration |
| VII YAGNI | PASS (justified) | Generic `ReadModel<TData>` is an owner decision (DEC-4) for reuse by Availability; no new packages |
| IX Encapsulation | PASS | Abstract generic `ReadModel<TData>` in Shared (protected setters, shared `Apply`); each module copy is an `internal sealed` subclass with a private ctor and `internal static Upsert(TEvent)` (research.md R3); `ManagementGroup.Version` private set, raised only inside domain methods |
| X GUID v7 | PASS | Message ids already `Guid.CreateVersion7()`; read-model ids are references |
| XI DataProvider | PASS | Handlers keep using data providers; the row lock lives in the data provider; inbox/outbox code is infrastructure, not a handler |
| XII–XIV | PASS | No request DTO change; naming per convention; InternalsVisibleTo unchanged |

Re-check after Phase 1: PASS, with no new violations.

## Project Structure

### Documentation (this feature)

```text
specs/017-inbox-outbox-pattern/
├── spec.md
├── plan.md              # this file
├── research.md          # R1–R6
├── data-model.md
├── quickstart.md
├── contracts/events.md  # in-process event contracts; HTTP: no change
└── tasks.md             # /speckit-tasks
.specify/decisions/ADR-003-reliable-integration-events.md   # AC-11 (written in phase A)
```

### Source Code (repository root)

```text
backend/src/Shared/ThingsBooksy.Shared.Abstractions/
├── Events/Users/UserSignedUp.cs, UserData.cs                      # additive fields (contracts/events.md)
├── Events/ManagementGroups/GroupCreated|GroupMemberAdded|GroupMemberRemoved|GroupDeleted.cs, GroupState.cs
└── Messaging/IReadModelEvent.cs                                    # new
backend/src/Shared/ThingsBooksy.Shared.Infrastructure/
├── Messaging/Outbox/ (OutboxBroker, EfOutbox, EfInbox, InboxMessage, OutboxOptions, OutboxProcessor, cleanup processors, Extensions)
├── Messaging/Brokers/InMemoryMessageBroker.cs                       # outbox path always on
├── Postgres/ (Extensions: decorator registration order, TransactionalCommandHandlerDecorator + 2-type-param variant, UnitOfWorkTypeRegistry)
├── ReadModels/ReadModel.cs                                          # new abstract generic copy (module subclasses)
└── Extensions.cs                                                    # registration order after module.Register
backend/src/Bootstrapper/ThingsBooksy.Bootstrapper/ (Program.cs order, appsettings.json outbox.enabled=true + retry numbers)
backend/src/Modules/Users/        .Migrations (inbox/outbox columns)
backend/src/Modules/ManagementGroups/
├── .Core/Domain/ManagementGroup.cs (Version), Features/{Create,AddGroupMember,RemoveGroupMember,DeleteManagementGroup}  # version + state in events, row lock in data providers
├── .Core/ReadModels + DAL/Configurations (user copy as ReadModel<UserData>), Events/Handlers/UserSignedUpHandler.cs
├── .Core/Features/{AddGroupMember,GetGroupMembers}/DataProviders   # e-mail lookup / join on the new copy
└── .Migrations (Version column, user copy table recreated, inbox/outbox columns)
backend/src/Modules/Resources/
├── .Core/ReadModels + DAL/Configurations (ReadModel<GroupState>; membership table removed)
├── .Core/Events/Handlers/ (one apply-state path for the 4 group events + existing GroupDeleted cascade)
├── .Core/Features/*/DataProviders (owner/member checks and GetGroupAsync on the group copy)
└── .Migrations (copy tables dropped/recreated, inbox/outbox columns)
backend/src/**/IntegrationTests/  # test seams (R6), factories/clients adapted (ASM-19), new acceptance tests
```

**Structure Decision**: existing modular-monolith layout. No new project, except the unit-test projects that CLAUDE.md says must be created before unit tests are written: `ThingsBooksy.Shared.Tests.Unit` (ReadModel apply rule, back-off schedule) and `ThingsBooksy.Modules.ManagementGroups.Tests.Unit` (version raising).

## Delivery phases (DEC-1)

1. **Skeleton (data shapes only)**: the inbox fields; `OutboxOptions` numbers; `ReadModel<TData>` with its EF mappings and tables; `IReadModelEvent`, `UserData`, `GroupState` and the additive event fields; `ManagementGroup.Version`. The new copy tables get new names, and the old copy entities stay in place so that the existing code compiles. Then **one migration per module, written by the developer** (Users, ManagementGroups, Resources), followed by the G2b migration review. At the end of phase B the old copy entities are removed and the ManagementGroups and Resources migrations are regenerated (constitution VI) to drop the old tables, with no data conversion (DEC-7), followed by G2b again.
2. **Acceptance tests (blind)**: test seams (R6), adapted factories and clients (ASM-19), and tests for AC-1..AC-15. They are red.
3. **Phase A behaviour**: AC-1..AC-7, AC-9..AC-11. Covers R1, R2, R5, inbox idempotency, the `UserSignedUp` copy upsert and ADR-003. Checkpoint: phase-A acceptance tests green.
4. **Phase B behaviour**: AC-8, AC-12..AC-15. Covers R4 version and snapshot, the Resources apply-state path, and access checks on the group copy. Checkpoint: all acceptance tests green.
5. Gate, sighted tests, reviews, guards and DoD, as in the runbook.

## Risks

- **Npgsql 10 rc.2 JSON mapping** of a generic complex type (R3). Verify in the skeleton. If complex-type `ToJson` is not supported, use an owned type with `ToJson`; the stored shape is the same.
- **Decorator registration order** (R1) changes behaviour for every command. The acceptance tests prove atomicity (AC-2), and a registration test asserts that every resolved `ICommandHandler` is wrapped.
- **Test-suite timing**: the background delivery adds up to about 2 s per event-dependent test. The shared wait helper keeps tests deterministic.
- **The e-mail expression index is raw SQL in a generated migration**. When the migration is regenerated within the story, the developer must re-add it; this is flagged in the migration task.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| Generic `ReadModel<TData>` with jsonb (no current second consumer) | Owner decision DEC-4: one copy pattern for Availability | Typed copy tables (recommended by discovery) were rejected by the owner |
