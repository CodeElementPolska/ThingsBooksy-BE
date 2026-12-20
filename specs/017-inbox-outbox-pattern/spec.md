# Feature Specification: Integration events between modules are never lost or processed twice

**Feature Branch**: `017-inbox-outbox-pattern`  
**Created**: 2026-10-09  
**Status**: Draft (G2 package, discovery rounds 1-4)  
**Input**: GitHub Story #61 (epic #48 Reliable communication between modules). Source of truth for scope: `runs/017-inbox-outbox-pattern/story.md`. Facts: `runs/017-inbox-outbox-pattern/discovery/facts.jsonl` (F-0..F-11). Owner decisions: `discovery/decisions.jsonl` (DEC-1..DEC-7). Assumptions: `discovery/assumptions.jsonl` (ASM-1..ASM-19).

Modules learn about each other's changes only through integration events. Today an event is published after the change is saved and outside any transaction, and a failing handler only logs the error, so the event is lost for good (F-0, F-2, F-3). This story makes delivery reliable: **at-least-once delivery, the effect applied once, and no out-of-order overwrite**. The one effect a user feels is that access to a group's resources follows group membership. There is no new endpoint and no new screen.

**Delivery shape (DEC-1).** This is one story delivered in two behaviour phases, each with its own acceptance checkpoint. **Phase A** covers reliable delivery: User Stories 1 and 2, i.e. AC-1..AC-7 and AC-9..AC-11. **Phase B** covers membership and access: User Story 3, i.e. AC-8 and AC-12..AC-15. All production data shapes, for both phases, come first in a single skeleton step with one migration per module.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Nothing is lost (Priority: P1, phase A)

A user signs up and the application restarts a moment later. After the restart the user can still be added to a group by e-mail. If saving the sign-up failed, no other module ever hears of it. The three event-driven behaviours of today keep working. They now complete in the background within a fixed window.

**Why this priority**: losing events is the defect the epic exists for. Every later module (Availability) builds on event-fed copies.

**Independent Test**: integration tests with delivery switched on. (a) Commit a change while no delivery worker runs, dispose the host, start a fresh host on the same database, and assert delivery (ASM-18a). (b) Force the save to fail and assert that nothing is delivered. (c) Run the three regression journeys and wait up to the window.

**Acceptance Scenarios**:

1. **AC-1** Given a change in one module that produces an integration event for another module (for example, a user signs up), When the application stops after the change is saved and before the receiving module has processed the event, and is then started again, Then after the restart the receiving module processes the event and shows the change (for example, the new user can be added to a group by e-mail).
2. **AC-2** Given a change in one module that would produce an integration event, When saving the change fails and nothing is stored, Then no event is stored for delivery and no event is delivered to any other module.
3. **AC-9** Given the three event-driven behaviours of today, When each is performed after this story, Then each gives the same result as before this story within **10 seconds** (the delivery window, DEC-6). The three behaviours are: (a) a signed-up user can be added to a group by e-mail; (b) a created group can get resource schemas from its owner; (c) an added member can read the group's resources. A user who acts inside the window gets, unchanged, the response the application gives today for a not-yet-known user or group (F-11): (a) 404 `user_not_found` "User with email '<e-mail as sent>' was not found."; (b) the owner's `POST /resources/schemas` → 400 `resources_domain` "Group not found."; (c) the member's read → 403 `resources_forbidden` "Access to this group is forbidden.".
4. **AC-10** Given every environment configuration shipped in the repository (`appsettings.json`, `appsettings.Development.json`, `appsettings.Docker.json`, the Docker compose environment and the integration-test host), When the application starts with it, Then reliable delivery is switched on, and no shipped configuration runs with it switched off (ASM-4).

---

### User Story 2 - Errors are retried, then set aside (Priority: P1, phase A)

A receiving module fails to process an event because of a temporary problem. The event is retried and the change lands. A duplicate delivery changes nothing. An event that keeps failing is set aside after a limited number of attempts: it is marked as failed, kept, and logged with its business identifiers. Everything else keeps flowing. Re-driving a set-aside event is manual work outside this story.

**Why this priority**: without retry and park, "at-least-once" either loses events or blocks the queue (rejected alternatives in the story).

**Independent Test**: a test-only decorator makes a receiving handler fail N times or always (ASM-18b); a test log sink captures the error entry (ASM-18c); a second, healthy event is sent alongside the failing one.

**Acceptance Scenarios**:

1. **AC-3** Given an event whose handling in the receiving module fails on the first attempt and succeeds on a later one, When delivery is retried, Then the receiving module applies the change exactly as if the first attempt had succeeded.
2. **AC-4** Given the same event (same event identity, i.e. the message id assigned at publish, ASM-6) that reaches the same receiving module twice, When the receiving module gets the second copy, Then its data looks exactly as after the first copy and the effect is applied once. This holds for every receiving handler, including the user copy (ASM-7) and the group-deletion cascade.
3. **AC-5** Given an event whose handling fails on every attempt, When **5 attempts** have failed (waits of 1, 2, 4 and 8 seconds between them, DEC-6), Then the event is marked as failed for that receiving module and stays stored: it is neither deleted (including by cleanup, ASM-17) nor retried.
4. **AC-6** Given an event that has just been marked as failed (AC-5), When it is marked, Then one entry at Error level is written to the application log. The entry names the event type, the receiving module, the reason of the last failure, and the event's business identifiers. For a membership event these are the group id and the user id; for a group event the group id; for a sign-up event the user id.
5. **AC-7** Given an event marked as failed in one receiving module (AC-5), When further events arrive for that module and for other modules, Then they are delivered and processed normally.
6. **AC-11** Given the story is finished, When the architecture decision records are read, Then `.specify/decisions/ADR-003-reliable-integration-events.md` (shape of ADR-002, ASM-10) describes: the delivery guarantee (at-least-once, effect once, no out-of-order overwrite); the transaction shape (DEC-2); the retry-then-park rule with its numbers (DEC-6); the read-model copy rule (DEC-3, DEC-4, DEC-5). It also states plainly that a parked member removal means the removed person keeps access until someone acts manually, a residual risk the owner accepted.

---

### User Story 3 - Access to a group's resources follows membership (Priority: P2, phase B)

The group owner removes a member. Within 10 seconds, for every Resources call on that group's data, the removed person gets exactly what a never-member gets today. Nothing in the group is deleted. Membership events applied late or out of order never restore access the person no longer has. A person who is removed and then added again gets access back.

**Why this priority**: this is the authorization effect that motivates the story. It builds on phase A delivery.

**Independent Test**: integration tests against the 10 Resources calls (baseline below). Ordering tests deliver membership events for one person in reverse order, using the test-only seams.

**Acceptance Scenarios**:

1. **AC-8** *(role: removed member)* Given a member of a group who could use the group's resources, and the group owner has removed that member from the group, When the removal has been delivered to Resources and the removed person makes any Resources call on that group's data, Then each call gives exactly the response in the "never-member" column of the access baseline below. The calls are: list, read, create, update or delete of schemas and instances, including the instance list called without a group filter.
2. **AC-12** *(role: removed member)* Given normal operation (no failing events) and the group owner removes a member, When **10 seconds** have passed since the removal (DEC-6), Then the removed person gets the responses described in AC-8.
3. **AC-13** *(role: member)* Given a group with schemas and instances and a member who is then removed, When the removal has been delivered to Resources, Then every schema and instance of the group is unchanged and still visible to the owner and to the remaining members, and nothing is deleted. Only the owner can create or change schemas and instances, and the owner cannot be removed, so a removed member owns nothing in Resources (ASM-3).
4. **AC-14** Given two membership changes for the same person in the same group (for example, added and then removed), where the event of the earlier change is delivered to Resources after the event of the later one, When both have been delivered, Then the person's access in Resources matches their latest membership state in ManagementGroups. The same holds for a deleted group: a late "group created" or membership event never makes a deleted group usable again in Resources.
5. **AC-15** *(role: member)* Given a person who was removed from a group and then added to the same group again, When both changes have been delivered to Resources (in any order of arrival), Then the person can use the group's resources like any other member.
6. **AC-16** *(role: owner)* Given a deleted group that its owner restores, When the restore has been delivered to Resources, without any further membership change, Then the owner and the members can use the group in Resources again. Schemas and instances removed by the earlier deletion do not come back. A deletion event that arrives after the restore removes nothing (DEC-15).
7. **AC-17** Given a stored event that cannot be read (unknown type, damaged payload), or cannot be delivered for a reason outside the receiving module's handler, When the delivery worker reaches it, Then it is set aside like any other failed event: it stays stored, is not retried any more and is logged once as an error. Later events of the same module are still delivered (DEC-16).

---

### Access baseline (AC-8, AC-12)

A **never-member** is a signed-in user who is neither the owner nor a member of group G. Today they get the following responses (F-5). Every error body has the shape `{ "errors": [ { "code", "message" } ] }`. A removed member MUST get the same response, row by row.

| # | Call | Never-member response today |
|---|---|---|
| 1 | `GET /resources/schemas?groupId=G` | 403 `resources_forbidden` "Access to this group is forbidden." |
| 2 | `GET /resources/schemas/{id}` (schema of G) | 403 `resources_forbidden` "Access to this group is forbidden." |
| 3 | `GET /resources/instances?groupId=G` (and/or `resourceSchemaId` of a schema of G) | 403 `resources_forbidden` "Access to this group is forbidden." |
| 4 | `GET /resources/instances` with neither `groupId` nor `resourceSchemaId` | 400 `resources_domain` "Either GroupId or ResourceSchemaId must be provided." |
| 5 | `GET /resources/instances/{id}` (instance of G) | 403 `resources_forbidden` "Access to this group is forbidden." |
| 6 | `POST /resources/schemas` (groupId G) | 403 `resources_forbidden` "Only the group owner may create a resource schema." |
| 7 | `PUT /resources/schemas/{id}` (schema of G) | 403 `resources_forbidden` "Only the group owner may update a resource schema." |
| 8 | `DELETE /resources/schemas/{id}` (schema of G) | 403 `resources_forbidden` "Only the group owner may delete a resource schema." |
| 9 | `POST /resources/instances` (schema of G) | 403 `resources_forbidden` "Only the group owner may create a resource instance." |
| 10 | `PUT /resources/instances/{id}` (instance of G) | 403 `resources_forbidden` "Only the group owner may update a resource instance." |
| 11 | `DELETE /resources/instances/{id}` (instance of G) | 403 `resources_forbidden` "Only the group owner may delete a resource instance." |

Rows 6-11 are already 403 for a member who is not the owner. For a removed member they stay 403 with the same message. Rows 1-3 and 5 change from 200 (while a member) to 403.

### Edge Cases

- **A removal event is parked (AC-5)**: the removed person keeps read access until someone acts manually. AC-6 logs it with the group id and user id. This is the accepted residual risk (AC-11). There is no re-drive endpoint (out of scope).
- **Two membership changes of one group at the same moment**: they are serialised on the group (ASM-14), so each gets its own version and a full, consistent member list. No new HTTP error appears.
- **Group deleted, then a late membership or "group created" event**: the Resources copy stays deleted (highest version wins, ASM-13). Resources answers for a deleted group exactly as it does today for a group it does not know: create schema → 400 `resources_domain` "Group not found."; reads → 403 `resources_forbidden` (F-11).
- **Group restored after deletion**: Restore raises the group version and publishes `GroupRestored` with the group's state (AC-16, DEC-15; replaces ASM-8). Resources unlocks the group at once. Schemas and instances removed by the deletion stay removed. If the deletion event arrives after a newer event, its version is lower than the copy's, so neither the copy nor any schema or instance changes.
- **An event that cannot be read or delivered**: an unreadable event is set aside at once, because a retry cannot help. A delivery failure outside the handler is retried with the limits of FR-004 and then set aside (AC-17, DEC-16).
- **Redelivery after the inbox has cleaned up an old processed row**: harmless. Copies ignore versions they already have, and the remaining effects are idempotent (ASM-17).
- **Resources' own lifecycle events** (schema/instance created/deleted) have no receiver. They go through the outbox and are completed with no delivery (ASM-9).
- **An existing development database after the upgrade**: the old copy tables are dropped and the new ones start empty (DEC-7). Existing groups have no Resources copy, so owners and members get today's "unknown group" answers. Existing users cannot be added by e-mail. The developer resets the development database after pulling this story.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A change and the integration events it produces MUST be committed in one database transaction of the producing module, or not at all (AC-1, AC-2, DEC-2). Every module command handler MUST run inside the module's transactional unit of work, including handlers that return a value (F-2).
- **FR-002**: Stored events MUST be delivered by a background worker to every receiving module. Delivery MUST survive an application restart. A stored event is complete only when every receiving module has processed it or set it aside (AC-1, AC-7).
- **FR-003**: Each receiving module MUST record each event identity it has processed and MUST NOT apply the same identity twice (AC-4, ASM-6).
- **FR-004**: A failing delivery to a receiving module MUST be retried up to 5 attempts in total, with waits of 1, 2, 4 and 8 s. After the 5th failure the event MUST be marked as failed for that module, keep its last error, stay stored, never be retried or cleaned up, and produce the AC-6 log entry (AC-3, AC-5, AC-6, DEC-6, ASM-17).
- **FR-005**: A failed or retrying event MUST NOT delay delivery of other events to the same or other modules (AC-7).
- **FR-006**: Reliable delivery MUST be on in every shipped configuration and in the integration-test host (AC-10).
- **FR-007**: The event-fed copies MUST use one generic read-model shape `ReadModel<TData>`: Id, Version, and Data stored as jsonb, where Data is the content carried by the read model's events (DEC-4). There are two copies. (a) The user copy in ManagementGroups: Id = user id, Version 1, Data { Email }. The e-mail stays unique and searchable. (b) One group copy per group in Resources: Id = group id, Version = group version, Data { OwnerId, MemberIds, Deleted } (DEC-5). The separate membership copy table is removed.
- **FR-008**: ManagementGroups MUST keep a version per group. Every create, member add, member remove, delete and restore of a group raises it by one, under a lock on the group (ASM-14, DEC-15). The member list MUST be read after the lock is held. Each group event MUST carry the group id, the new version and the group's resulting state (OwnerId, MemberIds, Deleted). Membership events also keep the user id of the changed member (ASM-15).
- **FR-009**: Resources MUST apply a group event only if its version is higher than the copy's version. A missing copy is created from the event. A lower or equal version changes nothing (AC-4, AC-14, AC-15, DEC-3). This includes the schema and instance cascade of a group deletion (AC-16). Two writers of the same copy MUST NOT overwrite a newer version with an older one.
- **FR-010**: Resources access checks MUST read owner and member status from the group copy. A copy with Deleted = true MUST be treated exactly like a missing copy (AC-8, ASM-13, ASM-16).
- **FR-011**: A removed member's Resources calls MUST give the never-member responses of the access baseline (AC-8, AC-12). Removing a member MUST NOT delete or change any schema or instance (AC-13).
- **FR-012**: Response codes, bodies and messages of every existing endpoint MUST stay unchanged. No endpoint is added or removed (no HTTP contract change).
- **FR-013**: The migrations MUST drop the old copy tables and create the new ones empty, with no data conversion (DEC-7). They MUST add the retry/park state to the inbox (or wherever delivery state is kept) in each module, and add the group version to ManagementGroups.
- **FR-015**: A stored event that cannot be read or delivered MUST be set aside in the producing module (kept, with its last error, never retried or cleaned up, one Error log entry) and MUST NOT hold back other events (AC-17, DEC-16).
- **FR-016**: Logging decorators wrap module command and query handlers. When retry numbers are missing from the configuration, or the attempt limit is not positive, the numbers of FR-004 apply; when there are more attempts than waits, the last wait repeats (DEC-17).
- **FR-014**: The ADR of AC-11 MUST be added. `specs/010-group-resources-management/contracts/shared-events.md` MUST get a pointer to it (ASM-11).

### Key Entities

- **Stored event (outbox entry)**: an event saved with the change that produced it. It has an identity (message id), a type, a payload and a creation time, and stays until every receiver has completed it.
- **Processed-event record (inbox entry)**: per receiving module and event identity. It records whether the event was processed, how many attempts were made, the last error, and whether the event was set aside.
- **ReadModel<TData>**: a generic event-fed copy with Id, Version and Data (jsonb).
- **UserReadModelData** (ManagementGroups): { Email }.
- **GroupReadModelData** (Resources): { OwnerId, MemberIds, Deleted }.
- **Group version** (ManagementGroups): a counter on the group, raised on every create, member change and delete.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An event whose change was committed is delivered after any number of restarts; in tests, 100% of the AC-1 scenarios pass.
- **SC-002**: In normal operation every event-driven behaviour completes within 10 s, and a removed member is blocked within 10 s.
- **SC-003**: A poisoned event is set aside after 5 attempts (about 15 s), produces exactly one error log entry with its business identifiers, and does not delay other events.
- **SC-004**: Delivering any event twice, or delivering two membership events of one person in reverse order, never changes the final state of a copy compared with in-order, once-only delivery.
- **SC-005**: All integration tests that existed before the story pass. Tests that seed or read the old copy tables are adapted to the new shape only (ASM-19).

## Assumptions

- The precondition holds: non-members are blocked on every Resources call today (ASM-1). The member-removal event already exists, and 017 adds no new event type (ASM-2).
- Simply switching on the existing outbox/inbox does not meet the criteria: the module-name lookup is empty for shared events, the save is not atomic, rows are marked sent too early, and there is no retry/park state. The shared messaging infrastructure is repaired as part of this story (ASM-5).
- Event identity is the existing message id (GUID v7) assigned at publish (ASM-6).
- Access checks load the single group copy by primary key. Only the e-mail lookup queries inside jsonb. The jsonb mapping technique is settled in plan research (ASM-16).
- The test seams needed (restart on the same database, failure injection, log capture, a wait helper of at least 10 s) do not exist yet and belong to the acceptance-test phase (ASM-18).
- Out of scope, as in the story: an external broker; reconciliation or backfill of lost data; manual re-drive and any endpoint or screen for failed events; alerts beyond the log entry; any frontend change; making outbox/inbox a mandatory module standard (story 2 of epic #48); new event types; any change of who may remove a member. Also out of scope: converting copies in existing development databases (DEC-7: reset instead).
- Follow-ups named for other sessions: the availability epic (#8, story #12, task #32) assumed "outbox off" and must be re-read against ADR-003. The `specs/015-*` statements "at-most-once, no outbox" are history (ASM-11).
