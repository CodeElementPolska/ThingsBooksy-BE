# ADR-003: Reliable Integration Events
**Status:** accepted
**Date:** 2026-10-09
**Feature:** 017-inbox-outbox-pattern

## Context
Modules learn about each other's changes only through integration events (`IMessageBroker`, contracts in `Shared.Abstractions`). Before story 017 an event was published after the change was saved and outside any transaction, and a failing handler only logged the error, so an event could be lost for good. The existing outbox/inbox code was switched off and, if switched on, was not atomic, marked rows sent too early and had no retry state. The transactional command decorator was registered before the modules added their handlers, so it wrapped none of them. Story 017 makes delivery reliable; the decisions below were taken by the owner (decisions DEC-2..DEC-7 of `runs/017-inbox-outbox-pattern/discovery/decisions.jsonl`).

## Decision 1 — Delivery Guarantee

**Decision**: Integration events between modules are delivered **at-least-once**, the effect is applied once in every receiving module, and an out-of-order event never overwrites newer data. Event identity is the message id (GUID v7) assigned at publish and stored as the outbox row id.

**Rationale**:
- At-least-once is the only guarantee an in-process outbox can give without a distributed transaction; "effect once" is then the receiver's job (inbox + version rule below).
- Losing an event is the defect epic #48 exists for; every later module (Availability) builds on event-fed copies.

**Consequences**:
- A receiver may see the same event twice and events in any order; it must stay correct in both cases.
- There is no external broker; delivery is a background worker of the application (`OutboxProcessor`).

---

## Decision 2 — Change and Events Commit in One Transaction (DEC-2)

**Decision**: Publishing an event adds an outbox row to the publishing module's own DbContext; the row is not saved on its own. Every module command handler (also handlers that return a value) runs inside the module's unit of work: begin transaction, handler, final `SaveChanges`, commit. The change and its events are written in the same database transaction, or not at all. The publishing module is the module of the command being handled (carried by `UnitOfWorkScope`), not the module of the event type. The decorators are registered after every module has registered its handlers (`AddModularDecorators` in `Program.cs`).

**Rationale**:
- Same guarantee as one global `SaveChanges` per request (DEC-7 of story 015) with a fraction of the change: the existing decorator is fixed instead of rewriting every handler and the data-provider convention.
- Handlers keep their code; publishing after `SaveChanges` no longer matters because both commit together.

**Consequences**:
- A handler may still call `SaveChanges` inside the transaction; the commit is the unit of work's final step.
- Publishing outside a module unit of work fails loudly instead of being lost.

---

## Decision 3 — Delivery Through the Receiver's Inbox, Retry, then Park (DEC-6)

**Decision**: The outbox worker polls every 1 s and delivers each uncompleted stored event, oldest first, to every receiving module (every module with an `IEventHandler<T>` for the type) through that module's inbox:
- The handler's effect and the "processed" mark commit in one transaction of the receiving module.
- A failed attempt is rolled back and retried: at most **5 attempts** per event and receiving module, with waits of 1, 2, 4 and 8 seconds between them (`outbox.maxAttempts`, `outbox.backoff`).
- After the 5th failed attempt the event is **parked** for that module: it keeps its last error, stays stored, is never retried and never cleaned up, and exactly one Error log entry names the event type, the receiving module, the reason of the last failure and the event's business identifiers (group id, user id).
- A receiver whose next attempt is not due is skipped, not awaited, so a failing or parked event never holds back other events for the same or other modules.
- A stored event is completed when every receiving module has processed or parked it. Events without receivers are completed at once.
- Reliable delivery is switched on in every shipped configuration (`outbox.enabled = true`).

**Rationale**:
- Retry per receiver (not one counter per stored event) keeps a single failing receiver from blocking or re-running the healthy ones.
- 5 attempts over about 15 s cover short hiccups without hiding a real poison event for long; normal delivery takes 1-2 s, well inside the 10 s delivery window.
- Parking keeps the evidence (row + log entry) instead of deleting it or retrying forever.

**Consequences**:
- An outage longer than about 15 s parks events; re-driving a parked event is manual work outside story 017 (no endpoint, no screen).
- The inbox row per module and message id is the deduplication record: a second delivery of a processed event changes nothing.

---

## Decision 4 — Read-Model Copies: Generic Shape and Version Rule (DEC-3, DEC-4, DEC-5)

**Decision**: Event-fed copies use one generic shape `ReadModel<TData>`: `Id`, `Version` and `Data` stored as jsonb, where `Data` is the content carried by the copy's events (`IReadModelEvent<TData>`). A copy applies an event only if the event's version is higher than the copy's version; a lower or equal version changes nothing, and a missing copy is created from the event. ManagementGroups keeps a version per group, raised by one on create, member add, member remove and delete under a lock on the group, and every group event carries the group's resulting state (`GroupState`: owner, member ids, deleted). Resources keeps one copy per group; a deleted copy is treated exactly like a missing copy.

**Rationale**:
- Highest version wins is correct for any arrival order and for duplicates, with no per-member bookkeeping (the whole member list travels with each event).
- One generic shape gives Availability and later modules a reusable copy rule (owner decision DEC-4).
- Old copy tables are dropped and the new ones start empty; development databases are reset (DEC-7).

**Consequences**:
- Membership events grow with the group size, and ManagementGroups must build the snapshot and raise the version in the same transaction.
- Effects that are not copies (the `GroupDeleted` cascade) rely on the inbox and stay idempotent.
- Group restore publishes nothing (pre-existing gap, out of scope).

---

## Residual Risk (accepted by the owner)

If a member removal event is parked, the removed person keeps access to the group's resources until someone acts manually. The Error log entry carries the group id and the user id so the case can be found. The owner accepted this residual risk for story 017 (DEC-6); manual re-drive, alerts and reconciliation are out of scope.

## Follow-up

- Availability epic (#8, story #12, task #32) assumed "outbox off" and must be re-read against this ADR.
- Story 2 of epic #48 (outbox/inbox as a mandatory module standard) may revisit the transaction shape of Decision 2.
- The statements "at-most-once, no outbox" in `specs/015-*` are history.

---

## Amendments
<!-- append-only: never edit sections above this line after initial write -->

### 2026-12-20 — Review round 1 of story 017

**Group restore is published (DEC-15; replaces the last consequence of Decision 4)**: Restoring a group raises its version under the lock on the group and publishes `GroupRestored` with the group's state. Resources unlocks the group at once, without a further membership change. Schemas and instances removed by the deletion do not come back. The cascade of `GroupDeleted` now follows the version rule too: a deletion event whose version is not higher than the copy's version removes nothing.

**Events that cannot be read or delivered are set aside (DEC-16; extends Decision 3)**: Delivery state also exists on the outbox row of the producing module (`Attempts`, `LastError`, `NextAttemptAt`, `FailedAt`).
- An event that cannot be read (unknown type, damaged payload) is set aside at once, because a retry cannot help.
- A delivery that fails outside the receiving module's handler is retried with the limits of Decision 3 (5 attempts, waits of 1, 2, 4 and 8 seconds) and then set aside. The other receivers of the event are still offered it on every attempt.
- An event that is set aside stays stored with its last error, is never retried or cleaned up, and produces one Error log entry. Later events of the same module are still delivered. Re-driving it is manual work, as for a parked event.

**`Version` is a concurrency token on every copy (extends Decision 4)**: Two writers of one copy, for example two application instances during a rolling restart, could both read an old version, and the later save could overwrite the newer state. The losing save now fails; the inbox records a failed attempt, and the retry reads the newer version. The token needs no table change.

**Member list read after the lock (clarifies Decision 4)**: The group lock and the member list are read in two statements. In PostgreSQL's READ COMMITTED mode, a single statement that waits for the lock would return the members from before the wait, so concurrent membership changes could publish a stale list under the highest version.
