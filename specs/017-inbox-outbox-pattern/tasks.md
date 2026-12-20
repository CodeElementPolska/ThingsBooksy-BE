---

description: "Task list for 017-inbox-outbox-pattern - integration events are never lost or processed twice"
---

# Tasks: Integration events between modules are never lost or processed twice

**Input**: Design documents from `/specs/017-inbox-outbox-pattern/` (plan.md, spec.md, research.md R1-R6, data-model.md, contracts/events.md, quickstart.md). The discovery record is in `runs/017-inbox-outbox-pattern/` (facts F-0..F-11, decisions DEC-1..DEC-7, assumptions ASM-1..ASM-19).
**Prerequisites**: plan.md and spec.md (AC-1..AC-15); every decision DECIDED; G2 PASSED.

**Tests**: REQUIRED (constitution V). Acceptance tests are written blind in Phase 4, after the skeleton and the migrations. Backend tests carry `[Trait("AC", "AC-n")]`. Expected red-first set (T024): AC-1, AC-3, AC-4, AC-5, AC-6, AC-7, AC-8, AC-10, AC-11, AC-12, AC-14, AC-15. The following may already be green before the behaviour exists, because today's code satisfies them: AC-2 (today a failed save never reaches the publish call, F-2), AC-9 (regression of today's behaviour) and AC-13 (removal deletes nothing today, ASM-3). They are kept as regression tests.

**Organization** (DEC-1): Phase 1 setup → Phase 2 skeleton (data shapes only) → Phase 3 conductor migrations + G2b → Phase 4 blind acceptance tests (all test infrastructure and all tests) → **Phase 5 = phase A** (US1 + US2: AC-1..AC-7, AC-9..AC-11) with a checkpoint → **Phase 6 = phase B** (US3: AC-8, AC-12..AC-15) with a checkpoint, which ends with removing the old copy entities and regenerating two migrations → Phase 7 polish and gates.

**Tasks are goals with acceptance.** Shapes are in `data-model.md`, mechanisms in `research.md`, event fields in `contracts/events.md`, and expected responses in the spec's access baseline. Nothing here is a code listing.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: [US1] nothing is lost, [US2] errors are retried then set aside, [US3] access follows membership
- **Actor tags**: `CONDUCTOR` (the main session, which also generates the migrations) and `OWNER` mark tasks that no delivery agent performs. Untagged Phase 2/5/6 tasks belong to be-writer; Phase 4 tasks belong to test-designer.
- File paths are repository-relative.

## Path Conventions

- `SH.ABS` = `backend/src/Shared/ThingsBooksy.Shared.Abstractions`
- `SH.INF` = `backend/src/Shared/ThingsBooksy.Shared.Infrastructure`
- `SH.IT` = `backend/src/Shared/ThingsBooksy.Shared.IntegrationTests`
- `BOOT` = `backend/src/Bootstrapper/ThingsBooksy.Bootstrapper`
- `USR` = `backend/src/Modules/Users/ThingsBooksy.Modules.Users`
- `MG` = `backend/src/Modules/ManagementGroups/ThingsBooksy.Modules.ManagementGroups`
- `RES` = `backend/src/Modules/Resources/ThingsBooksy.Modules.Resources`
- `X.Core`, `X.Migrations`, `X.IntegrationTests`, `X.Tests.Unit` follow from these prefixes.

---

## Phase 1: Setup

- [x] T001 CONDUCTOR Verify the start state and record it as a `NOTE` in `runs/017-inbox-outbox-pattern/journal.jsonl`. Branch is `017-inbox-outbox-pattern`; `node tools/fleet/status.js --story 017-inbox-outbox-pattern` exits 0 with G2 PASSED; `dotnet build backend/ThingsBooksy.slnx` is green; record the number of passing tests of `dotnet test backend/ThingsBooksy.slnx`. Also confirm that `node tools/fleet/ac-matrix.js --story 017-inbox-outbox-pattern` on the untouched tree does not count tests of stories 015/016 that carry `[Trait("AC","AC-n")]` with the same ids (fleet precondition, see 016 T002).
- [x] T002 Create the unit-test projects that CLAUDE.md says must exist before unit tests are written: `backend/src/Shared/ThingsBooksy.Shared.Tests.Unit` and `MG.Tests.Unit` (xUnit, referencing the project under test, added to `backend/ThingsBooksy.slnx`; the `.Core` InternalsVisibleTo per `.claude/conventions/internals-visible-to.md`). Acceptance: `dotnet test` discovers both projects (0 tests).

---

## Phase 2: Skeleton - production data shapes only (MUST compile; MUST NOT implement behaviour)

**Rule**: entities, EF configuration, contract and event records, and options. No handler, data provider, endpoint, decorator or processor logic changes. Existing publish sites and readers MUST compile unchanged; old copy entities stay in place until T034.

- [x] T003 [P] `SH.ABS/Messaging/IReadModelEvent.cs` (new) and `SH.ABS/Events/Users/UserData.cs`, `SH.ABS/Events/ManagementGroups/GroupState.cs` (new records). In `UserSignedUp`, `GroupCreated`, `GroupMemberAdded`, `GroupMemberRemoved` and `GroupDeleted`, add `Version` and `Data` as **optional init members**, so every existing `new X(...)` call still compiles, and implement `IReadModelEvent<TData>`. Acceptance: shapes exactly as in `contracts/events.md`; build green; no publish site edited.
- [x] T004 [P] `SH.INF/ReadModels/ReadModel.cs` (new): abstract generic `ReadModel<TData>` with Id, Version and Data, protected setters and constructor, and the shared `Apply(IReadModelEvent<TData>)` signature (higher version replaces, lower or equal does nothing; the body may be a placeholder until T028). It is public, so module `.Core` projects can derive from it (research.md R3; constitution IX is kept by the module subclasses of T007/T008).
- [x] T005 [P] `SH.INF/Messaging/Outbox/InboxMessage.cs`: add `Attempts`, `LastError`, `NextAttemptAt` and `FailedAt`. `SH.INF/Messaging/Outbox/OutboxOptions.cs`: add `MaxAttempts` and `Backoff`. Shapes come from `data-model.md`. Index `(SentAt, CreatedAt)` on the outbox mapping. Acceptance: all three module DbContexts compile, and their models show the new columns.
- [x] T006 [P] `MG.Core/Domain/ManagementGroup.cs`: add a `Version` property (long, private set). It is not raised anywhere yet. `MG.Core/DAL/Configurations/ManagementGroupConfiguration.cs`: required column, default 0.
- [x] T007 [P] ManagementGroups user copy: in `MG.Core/DAL/` add an `internal sealed` subclass of `ReadModel<UserData>` (private constructor, `internal static Upsert(UserSignedUp)`; temporary class name or namespace until T034), its EF configuration and a `DbSet`, in schema `management_groups`, with Data stored as one jsonb column (technique: research.md R3; verify it against Npgsql 10.0.0-rc.2 and note the result in the task output). Use a new table name, distinct from the old `user_read_models` (e.g. `user_copies`), so the old entity can keep compiling until T034. Acceptance: build green; `dotnet ef migrations has-pending-model-changes` (or the equivalent) shows the new table.
- [x] T008 [P] Resources group copy: in `RES.Core/DAL/` add an `internal sealed` subclass of `ReadModel<GroupState>` (private constructor, `internal static Upsert(TEvent)` for the four group events; temporary class name or namespace until T034), its EF configuration and a `DbSet`, in schema `resources`, with Data as one jsonb column and a new table name distinct from the old `group_read_models` (e.g. `group_copies`). The old `GroupReadModel` / `GroupMemberReadModel` stay until T034.
- [x] T009 CONDUCTOR `node tools/fleet/skeleton-check.js --story 017-inbox-outbox-pattern`. Expected files: `SH.ABS` events/messaging, `SH.INF` ReadModels and Outbox entity/options, `MG.Core/Domain` + `DAL`, `RES.Core/DAL`. If the checker rejects files outside `*/DAL/`, the conductor records the justification (shared contract records and the domain property are data shapes, research.md R3/R4) as a `NOTE`, or as a fleet defect if the checker cannot express it.

**Checkpoint**: build green; behaviour unchanged; all existing tests pass.

---

## Phase 3: Migrations (conductor only) + G2b

- [x] T010 CONDUCTOR Generate one migration per module (constitution VI): `USR.Migrations` (inbox columns, outbox index), `MG.Migrations` (inbox columns, outbox index, `ManagementGroups.Version`, the new user-copy table **plus a raw-SQL unique expression index on the e-mail inside Data**, research.md R3), and `RES.Migrations` (inbox columns, outbox index, new group-copy table). Do **not** drop the old copy tables yet; that happens in T035 (DEC-7). Refresh `generated/core-surface.json` with the tooling, run `node tools/fleet/migration-check.js --story 017-inbox-outbox-pattern` and close G2b through `decide.js` after the owner's answer that names the migration sha.

**Checkpoint**: databases have the new shapes; behaviour unchanged.

---

## Phase 4: Acceptance tests - blind pass (test infrastructure and all tests)

**Rule**: the tests are written from `spec.md`, `contracts/events.md`, `data-model.md`, `generated/core-surface.json` and the test conventions, without reading production source. Arrange = EF + domain factories; raw SQL is allowed only for another module's schema, with a comment. Every new test is tagged with its AC.

- [x] T011 Test infrastructure in `SH.IT/`. (a) The factory sets `outbox:enabled=true` explicitly. (b) One shared wait helper with a timeout of at least 12 s replaces the per-class `WaitUntilAsync` copies (F-9). (c) A host-builder helper creates a second host on the **same** database with configuration overrides, used for the restart test (`outbox:startDelay` far in the future on the first host, research.md R6). (d) A test log sink captures structured log events of a host; if the host cannot accept it without production change, name the required seam in the result so T025 adds it. (e) A failure-injection decorator registers around one `IEventHandler<T>` and fails N times or always, optionally only for chosen events. (f) A save-failure interceptor makes `SaveChanges` of one chosen DbContext throw. (g) The AC-5 test may lower the back-off through configuration on its own host; the attempt count stays 5.
- [x] T012 Adapt the seeding and reading helpers to the new copy shapes (ASM-19). `MG.IntegrationTests/Clients/ManagementGroupsUserFactory.cs` seeds `ReadModel<UserData>`. `RES.IntegrationTests/Clients/ResourcesGroupReadModelFactory.cs` seeds `ReadModel<GroupState>` (owner, member list, version). `ResourcesTestClient` / `ManagementGroupsTestClient` read the new copies; the raw SQL on `resources.*` targets the new table, and the comment explains why raw SQL is used. `ResourcesUpgradeFromMainTests` seeds the new copy. Existing tests keep their arrange and assert intent.
- [x] T013 [P] [US1] AC-10: new `MG.IntegrationTests/Messaging/DeliveryConfigurationTests.cs`. Load each shipped `appsettings*.json` of `BOOT` the way the host does for its environment (Production default, Development, Docker); each resolves `outbox:enabled` to true. The test host runs with delivery on.
- [x] T014 [P] [US1] AC-1: new `MG.IntegrationTests/Messaging/DeliveryAfterRestartTests.cs`. Sign up through `POST /users/sign-up` on a host whose delivery has not started; dispose that host; start a second host on the same database. Within 10 s the user copy in ManagementGroups exists (EF) and `POST /management-groups/{id}/members` by that e-mail succeeds.
- [x] T015 [P] [US1] AC-2: new `MG.IntegrationTests/Messaging/FailedSaveNoEventTests.cs`. With the save-failure interceptor on the ManagementGroups DbContext, a membership change fails. Then: no outbox row exists in `management_groups`; after the 10 s window the Resources copy of the group is unchanged (raw SQL on `resources`, with a comment).
- [x] T016 [P] [US1] AC-9: new `RES.IntegrationTests/Events/EventDrivenRegressionTests.cs`, covering the three journeys of spec AC-9: (a) signed-up user added by e-mail; (b) a group created through ManagementGroups can get a schema through `POST /resources/schemas`; (c) an added member reads `GET /resources/schemas?groupId=`. Each succeeds within 10 s. Inside the window each gives today's unknown-user / unknown-group answer.
- [x] T017 [P] [US2] AC-3: new `RES.IntegrationTests/Events/RetryTests.cs`. The Resources handler for `GroupMemberAdded` fails once. After retry, the group copy equals the copy produced without the failure, and the inbox row shows processed with 2 attempts.
- [x] T018 [P] [US2] AC-4: new `RES.IntegrationTests/Events/DuplicateDeliveryTests.cs` and `MG.IntegrationTests/Messaging/DuplicateDeliveryTests.cs`. The same message id is delivered twice (Arrange: after processing, mark the outbox row uncompleted again through EF). Afterwards the copy, the instances and schemas (`GroupDeleted` cascade) and the user copy are exactly as after the first delivery, with no error and no parked row.
- [x] T019 [P] [US2] AC-5 + AC-6: new `RES.IntegrationTests/Events/ParkingTests.cs`. A handler that always fails is attempted 5 times, then the inbox row has `FailedAt` and `LastError` set and is never retried (attempts stay 5 after a further wait) and never cleaned up. Exactly one Error log entry names the event type, the receiving module, the last failure reason, the group id and the user id.
- [x] T020 [P] [US2] AC-7: new `RES.IntegrationTests/Events/IsolationTests.cs`. While one event is failing or parked for Resources, another group's membership event (Resources) and a sign-up (ManagementGroups) are processed within 10 s.
- [x] T021 [P] [US2] AC-11: new `RES.IntegrationTests/Architecture/ReliableDeliveryAdrTests.cs`. The file `.specify/decisions/ADR-003-reliable-integration-events.md` exists (located from the test assembly up to the repository root) and states the guarantee, the 5 attempts and back-off, the read-model version rule, and the residual risk of a parked member removal (key phrases from spec AC-11).
- [x] T022 [P] [US3] AC-8 + AC-12 + AC-13: new `RES.IntegrationTests/Access/RemovedMemberAccessTests.cs`. Arrange a group in ManagementGroups (EF), its Resources copy with the member (EF, same version), and schemas and instances (EF). Positive control first: before the removal the member gets 200 on rows 1-3 and 5, which proves that the copy is read. Then the owner removes the member through `DELETE /management-groups/{id}/members/{memberId}`. Within 10 s, every one of the 11 calls of the spec's access baseline gives the "never-member" response (status, code, message). The schemas and instances are unchanged in the database and the owner still reads them.
- [x] T023 [P] [US3] AC-14 + AC-15: new `RES.IntegrationTests/Events/MembershipOrderingTests.cs`. (a) Positive control: after Added alone has been delivered, the person has member access. Then added and removed, with the Added event failing its first attempt so it arrives after the removal: the person stays without access. (b) Removed then re-added, both arrival orders: the person has member access. (c) `GroupCreated` failing its first attempt while `GroupDeleted` is processed: the copy stays deleted, and the owner's `POST /resources/schemas` gives today's unknown-group answer.
- [x] T024 CONDUCTOR Build the test projects. `node tools/fleet/red-first-prover.js --story 017-inbox-outbox-pattern --ac AC-1,AC-3,AC-4,AC-5,AC-6,AC-7,AC-8,AC-10,AC-11,AC-12,AC-14,AC-15` → RED. The AC-2, AC-9 and AC-13 tests are allowed to be green (see header). `node tools/fleet/ac-matrix.js --story 017-inbox-outbox-pattern` → every one of the 15 criteria has a test.

**Checkpoint**: RED proven.

---

## Phase 5: Phase A - User Stories 1 and 2 (reliable delivery)

**Goal**: FR-001..FR-006, FR-014; AC-1..AC-7, AC-9..AC-11. **Independent test**: the T013-T021 tests are green, and every pre-existing test is green.

- [x] T025 [US1] Atomic outbox write (research.md R1). The transactional command decorators are registered after every module has registered its handlers, and they also wrap handlers that return a value (`SH.INF/Postgres/`, `SH.INF/Extensions.cs`, `BOOT/Program.cs` order). The publishing module comes from the command type being handled. `OutboxBroker` / `EfOutbox` add the rows to that module's scoped DbContext, without a new scope and without their own save. Add the test seam named by T011(d) if one was reported. Acceptance: a unit or integration test asserts that every resolved module `ICommandHandler` is wrapped; AC-2 stays green and AC-1 is reachable.
- [x] T026 [US2] Delivery, retry and park (research.md R2) in `SH.INF/Messaging/Outbox/`. The processor delivers each unfinished outbox row to every receiving module through its inbox. The handler effect and `ProcessedAt` commit in one transaction of the receiver. On failure: attempts, last error, next attempt (1/2/4/8 s); on the 5th failure, `FailedAt` plus one Error log entry with event type, receiving module, last error and business identifiers (group id / user id from the event). Rows that are not due are skipped, not awaited. An outbox row is completed when all receivers are processed or parked. Cleanup never deletes parked rows (ASM-17). Unit tests for the back-off schedule in `Shared.Tests.Unit`. Acceptance: AC-3..AC-7 green.
- [x] T027 [US1] Configuration (AC-10): `BOOT/appsettings.json` `outbox.enabled = true`, plus `maxAttempts` and `backoff` per DEC-6. In-memory channel delivery is no longer used for integration events while the outbox is on. Acceptance: AC-10 green.
- [x] T028 [US2] ManagementGroups user copy on `ReadModel<UserData>` (ASM-7, ASM-15): `UserSignedUpHandler` upserts through `ReadModel.Upsert` / `Apply`; `UserSignedUp` is published with `Version = 1` and `Data`; the e-mail lookup in `MG.Core/Features/AddGroupMember/DataProviders/` and the join in `MG.Core/Features/GetGroupMembers/DataProviders/` read the new copy with unchanged responses. Unit tests for `ReadModel.Apply` (higher / equal / lower version) in `Shared.Tests.Unit`. Acceptance: AC-1, AC-4 (user copy) and AC-9a green; all ManagementGroups tests green.
- [x] T029 [P] [US2] ADR (AC-11, FR-014): write `.specify/decisions/ADR-003-reliable-integration-events.md` in the shape of ADR-002, with decisions DEC-2 (transaction), DEC-6 (retry/park numbers), DEC-3/4/5 (copy rule), the guarantee, the accepted residual risk of a parked removal, and the follow-up for the availability epic. Add a pointer line to `specs/010-group-resources-management/contracts/shared-events.md` (ASM-11). Acceptance: AC-11 green.
- [x] T030 [US1] Phase A checkpoint: `dotnet test backend/ThingsBooksy.slnx`. The T013-T021 tests are green, every pre-existing test is green, and the US3 tests may still be red. CONDUCTOR records a `NOTE` and stops for the owner's phase-A acceptance (DEC-1).

**Checkpoint**: phase A accepted.

---

## Phase 6: Phase B - User Story 3 (access follows membership)

**Goal**: FR-007..FR-011, FR-013; AC-8, AC-12..AC-15. **Independent test**: the T022-T023 tests are green.

- [x] T031 [US3] Group version and snapshot in ManagementGroups (research.md R4, ASM-14, ASM-15). `ManagementGroup` domain methods: create sets Version 1; add member, remove member and delete raise it by 1. The add, remove and delete data providers load the group under a row lock. All four group events are published with `Version` and `Data` = the resulting `GroupState`; the membership events keep `UserId`. Unit tests for version raising in `MG.Tests.Unit`. Acceptance: existing ManagementGroups tests green, and responses unchanged.
- [x] T032 [US3] Resources apply path on `ReadModel<GroupState>` (FR-009). The handlers for `GroupCreated`, `GroupMemberAdded`, `GroupMemberRemoved` and `GroupDeleted` create the copy if it is missing and otherwise apply the event only if its version is higher. `GroupDeleted` additionally keeps today's cascade (soft-delete instances, hard-delete schemas), which is idempotent. Acceptance: the group copy in the database matches the highest-version state for every arrival order of the T023 scenarios (asserted via EF); AC-14 and AC-15 become green with T033.
- [x] T033 [US3] Resources access checks and group lookups in every `RES.Core/Features/*/DataProviders/` that uses the old copies (F-7 list: 6 owner checks, 4 member checks, 4 `GetGroupAsync`) read the single group copy by id. A copy with `Deleted = true` behaves as a missing copy (ASM-13, ASM-16). Responses are unchanged for owners, members and never-members. Acceptance: AC-8, AC-12, AC-13, AC-14 and AC-15 green; every pre-existing Resources test green.
- [x] T034 [US3] Remove the old copy entities, configurations and DbSets: `MG.Core/ReadModels/UserReadModel.cs`, `RES.Core/ReadModels/GroupReadModel.cs` and `GroupMemberReadModel.cs`, with their configurations. After T028/T032/T033, nothing references them. Acceptance: build green; a search finds no reference.
- [x] T035 CONDUCTOR Regenerate the story migrations of **ManagementGroups and Resources** (constitution VI: `migrations remove` + `migrations add`, never stacked). They now also drop `management_groups.user_read_models`, `resources.group_read_models` and `resources.group_member_read_models`, with no data conversion (DEC-7). Re-add the raw-SQL e-mail index. Re-run `migration-check.js` and re-confirm G2b with the owner (new sha).
- [x] T036 [US3] Phase B checkpoint: `dotnet test backend/ThingsBooksy.slnx` is fully green (AC-1..AC-15 and every pre-existing test). CONDUCTOR records a `NOTE`.

**Checkpoint**: all criteria green.

---

## Phase 7: Polish & gates

- [x] T037 Sighted test pass over the coverage-gap report (`node tools/fleet/coverage-gaps.js --story 017-inbox-outbox-pattern`). Branches of the new code not exercised by the blind tests get a test tagged with an AC or `UNSPECIFIED` (an `UNSPECIFIED` test is a decision for the owner).
- [x] T038 `dotnet format backend/ThingsBooksy.slnx`, then `--verify-no-changes`.
- [ ] T041 [US3] Review round 1, data shapes only: `SH.ABS/Events/ManagementGroups/GroupRestored.cs` (shape of `GroupDeleted`, see contracts/events.md) and the four new `OutboxMessage` fields `Attempts`, `LastError`, `NextAttemptAt`, `FailedAt` (data-model.md), shaped like the same fields of `InboxMessage`. No behaviour.
- [ ] T042 CONDUCTOR Regenerate the story migrations of Users, ManagementGroups and Resources for T041 (remove + add; re-add the raw-SQL e-mail index).
- [ ] T043 [US3] Tests for review round 1, written before the fix: concurrent membership changes of one group publish a complete member list (AC-14); a group deletion that arrives after a newer event removes no schema or instance (AC-16); restore unlocks the group in Resources for owner and members with no further change (AC-16); an unreadable event and an undeliverable event are set aside, logged once and do not hold back a later event (AC-17); a parked event survives inbox and outbox cleanup (AC-5); a stale write of a copy fails instead of overwriting a newer version (AC-14).
- [ ] T044 [US3] Behaviour for review round 1: member list read after the group lock in the add, remove and delete providers; the deletion cascade runs only when the event is applied; `Version` as a concurrency token on both copies; restore raises the version under the lock and publishes `GroupRestored`, with a Resources handler; unreadable and undeliverable events set aside (FR-015); the unreachable nested-transaction branch of `PostgresUnitOfWork` removed (DEC-17); ADR-003 gets an entry under Amendments for DEC-15, DEC-16 and the concurrency token.
- [ ] T039 CONDUCTOR `node tools/fleet/gate.js --story 017-inbox-outbox-pattern` → GREEN (build, format, tests, swagger re-export, `contract-diff` CLEAR against `runs/017-inbox-outbox-pattern/contract-next.json` = no HTTP change, migration step, AC matrix).
- [ ] T040 CONDUCTOR Run the review rounds, guards, DoD and G3 per `docs/agent-fleet-v4/runbook-delivery.md`. Run the quickstart walk-through with the owner (OWNER), after resetting the development database (DEC-7). Show the diff to the owner; no commit without the owner's yes.

---

## Dependencies & Execution Order

- Phase 1 (T001, T002) → Phase 2 (T003-T008 in parallel → T009) → Phase 3 (T010, G2b) → Phase 4 (T011 → T012 → T013-T023 in parallel → T024) → Phase 5 (T025 → T026 → T027; T028 after T025; T029 in parallel; → T030, the owner's phase-A acceptance) → Phase 6 (T031 → T032 → T033 → T034 → T035 (G2b again) → T036) → Phase 7.
- T035 changes migrations that the Phase 4 tests run against. The tests seed only the new copies (T012), so they are unaffected.

### User story dependency

- US1 and US2 (phase A) need Phases 2-4. US3 (phase B) needs phase A, because delivery must be reliable before ordering matters (DEC-1 argument).

## Parallel Example

```text
# Phase 2: T003 | T004 | T005 | T006 | T007 | T008
# Phase 4 after T012: T013 | T014 | T015 | T016 | T017 | T018 | T019 | T020 | T021 | T022 | T023
# Phase 5: T029 alongside T025-T028
```

## Implementation Strategy

- **MVP = phase A** (US1 + US2): nothing is lost and nothing is applied twice; the owner accepts it at T030.
- **Phase B** adds the authorization effect on top. The old copy tables are dropped only at its end (T034/T035), so phase A runs on a database that still has them.
- Stop points for the owner: T010 (migrations + G2b), T030 (phase-A acceptance), T035 (regenerated migrations + G2b), G3.
