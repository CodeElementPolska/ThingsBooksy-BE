---
title: "Integration events between modules are never lost or processed twice"
source_issue: "#61"
epic: "#48 Niezawodna komunikacja między modułami — Outbox/Inbox jako standard każdego modułu"
why: "Modules learn about each other's changes only through integration events (sign-up, group created, member added). Today an event can be lost — on a handler error or a restart between saving the data and publishing — and nothing ever repairs it. The most serious consequence is authorization: Resources decides who may use a group's resources from its own copy of group membership, so a lost or never-delivered member removal leaves a removed person with access indefinitely. The owner wants delivery to be reliable (at-least-once, processed once, never applied out of order) in every module before the availability epic builds another module on event-fed copies."
acceptance_criteria:
  - id: AC-1
    given: "a change in one module that produces an integration event for another module (for example a user signs up)"
    when: "the application stops after the change is saved and before the other module has processed the event, and is then started again"
    then: "after the restart the other module processes the event and shows the change (for example the new user can be added to a group by e-mail)"
  - id: AC-2
    given: "a change in one module that would produce an integration event"
    when: "saving the change fails and nothing is stored"
    then: "no event is delivered to any other module"
  - id: AC-3
    given: "an event whose handling in the receiving module fails on the first attempt and succeeds on a later one"
    when: "delivery is retried"
    then: "the receiving module applies the change exactly as if the first attempt had succeeded"
  - id: AC-4
    given: "the same event (same event identity) that reaches the same receiving module twice"
    when: "the receiving module gets the second copy"
    then: "its data looks exactly as after the first copy (the effect is applied once)"
  - id: AC-5
    given: "an event whose handling fails on every attempt"
    when: "the retry limit set by discovery is reached"
    then: "the event is marked as failed and stays stored; it is neither deleted nor retried any more"
  - id: AC-6
    given: "an event that has just been marked as failed (AC-5)"
    when: "it is marked"
    then: "an error is written to the application log naming the event type, the receiving module, the reason of the last failure and the event's business identifiers (for a membership event: the group id and the user id)"
  - id: AC-7
    given: "an event marked as failed in one receiving module (AC-5)"
    when: "further events arrive for that and for other modules"
    then: "they are delivered and processed normally"
  - id: AC-8
    role: removed member
    given: "a member of a group who could use the group's resources, and the group owner has removed that member from the group"
    when: "the removal has been delivered to Resources and the removed person makes any Resources call on that group's data (list, read, create, update or delete of schemas and instances, including the instance list called without a group filter)"
    then: "each call gives exactly the response that a signed-in user who has never been a member of that group receives today for the same call"
  - id: AC-9
    given: "the three event-driven behaviours of today (a signed-up user can be added to a group by e-mail; a created group can get resource schemas; an added member can use the group's resources) (F-2)"
    when: "they are performed after this story"
    then: "each gives the same result as before this story at the latest after the delivery window fixed in the spec; a user acting inside that window gets the response the application gives today for a not-yet-known user or group, unchanged"
  - id: AC-10
    given: "every environment configuration shipped in the repository"
    when: "the application starts with it"
    then: "reliable delivery is switched on; no shipped configuration runs with it switched off"
  - id: AC-11
    given: "the story is finished"
    when: "the architecture decision records are read"
    then: "one record describes the delivery guarantee (at-least-once, effect once, no out-of-order overwrite), the retry-then-park rule, and states plainly that a parked member removal means the removed person keeps access until someone acts manually — a residual risk the owner accepted"
  - id: AC-12
    role: removed member
    given: "normal operation (no failing events) and the group owner removes a member"
    when: "the upper bound of seconds fixed in the spec has passed since the removal"
    then: "the removed person gets the responses described in AC-8"
  - id: AC-13
    role: member
    given: "a group whose schemas and instances include some created or owned by a member who is then removed"
    when: "the removal has been delivered to Resources"
    then: "every schema and instance of the group is unchanged and still visible to the remaining members; nothing is deleted"
  - id: AC-14
    given: "two membership changes for the same person in the same group, where the event of the earlier change is delivered to Resources after the event of the later one"
    when: "both have been delivered"
    then: "the person's access in Resources matches their latest membership state in ManagementGroups"
  - id: AC-15
    role: member
    given: "a person who was removed from a group and then added to the same group again"
    when: "both changes have been delivered to Resources"
    then: "the person can use the group's resources like any other member"
  - id: AC-16
    role: owner
    given: "a deleted group that its owner restores"
    when: "the restore has been delivered to Resources, without any further membership change"
    then: "the owner and the members can use the group in Resources again; schemas and instances removed by the earlier deletion do not come back, and a deletion event that arrives after the restore removes nothing"
  - id: AC-17
    given: "a stored event that cannot be read, or cannot be delivered for a reason outside the receiving module's handler"
    when: "the delivery worker reaches it"
    then: "it is set aside like any other failed event (kept, not retried any more, logged once as an error) and later events of the same module are still delivered"
out_of_scope:
  - "External message broker (RabbitMQ, Kafka) — delivery stays in-process, only the guarantee changes"
  - "Reconciliation or backfill of data already lost before this story (for Availability separately: #32)"
  - "Members removed from a group before this story keep their access in Resources; owner decision: only development databases exist, no one-off alignment"
  - "Manual re-drive of failed events, and any endpoint or screen that lists or shows failed or pending events (F-3: none exists today)"
  - "Alerts or monitoring beyond the log entry of AC-6"
  - "Any frontend change for the delivery window (AC-9) — the user gets today's response, no new message"
  - "Story 2 of epic #48: Outbox/Inbox as a mandatory module standard (constitution, convention, scaffold-module, architecture-guard check)"
  - "New events other than what AC-8, AC-14, AC-15 and AC-16 need to propagate membership changes to Resources"
  - "Any change of who may remove a member from a group"
rejected_alternatives:
  - option: "Retry a failing event forever"
    reason: "Owner decision: one poisoned event would load the system in a loop and could block the events behind it"
  - option: "Retry a failing event a few times, then delete it"
    reason: "Owner decision: the event disappears — exactly the loss this story removes"
  - option: "Propagating a member removal to Resources as a separate story"
    reason: "Owner decision: AC-8 is the only effect a user feels; if discovery finds removal is not propagated today, 017 adds it"
  - option: "A new, dedicated response or message for a removed member"
    reason: "Owner decision: a removed member gets exactly what a never-member gets today; no new wording to invent"
  - option: "Both stories of epic #48 in one story"
    reason: "Too big for one pass; enforcing the standard (story 2) has no value until the mechanism works"
  - option: "Story 2 (enforced module standard) first"
    reason: "It would enforce a mechanism that is switched off; new modules would be forced onto something not yet proven"
  - option: "A separate spike / ADR story before implementation"
    reason: "Discovery (session B) does the research and decisions; the ADR is an outcome of this story (AC-11)"
  - option: "Manual re-drive of parked events inside 017 (scope-2 / premortem-2)"
    reason: "Owner decision: an upper bound for normal delivery (AC-12), identifying log data (AC-6) and an explicit residual risk in the ADR (AC-11) are enough for now"
  - option: "Selling the story as reliability only, without the authorization claim (scope-2)"
    reason: "Owner decision: access following membership is the reason for the story; the residual risk is stated instead"
  - option: "One-off alignment of Resources membership copies for members removed before 017 (premortem-3)"
    reason: "Owner decision: only development databases exist; the consequence is named in out_of_scope"
  - option: "A frontend 'try again in a moment' message for the delivery window (premortem-6)"
    reason: "Owner decision: new UI outside the story; today's response is kept"
  - option: "Event versioning written as an acceptance criterion"
    reason: "Owner decision: ACs state the behaviour (AC-4, AC-14, AC-15); versioning is the owner's preferred mechanism for discovery to evaluate and critique"
  - option: "Leaving read-model storage (jsonb) out of 017"
    reason: "Owner decision: storing read models as jsonb is by default part of 017; discovery evaluates it and may argue against it"
blast_radius:
  modules:
    - "Users"
    - "ManagementGroups"
    - "Resources"
  touches_contract: false
  touches_authz: true
  touches_schema: true
  touches_ui: false
capability_map_version: "4882e0cf6c97ea4f4c0d950c2cc915846c7f509e0e21453992656015364d055e"
critique_refs:
  - "runs/017-inbox-outbox-pattern/critique/scope-critic.json"
  - "runs/017-inbox-outbox-pattern/critique/premortem-critic.json"
---

# 017 — Integration events between modules are never lost or processed twice

## Narrative

This is a technical enabler with one user-felt effect: access to a group's resources follows group membership. No new screen, no new endpoint. The copies of data each module keeps about the others (users in ManagementGroups, groups and members in Resources — F-2) must stay correct.

**Actors.** Group owner (adds and removes members), group member (uses the group's resources), removed member, any user who signs up. Operations people see only the application log (F-3: there is no diagnostics endpoint or screen).

**Journey 1 — nothing lost.** A user signs up; the application restarts a moment later. After the restart the user still reaches ManagementGroups and can be added to a group by e-mail (AC-1). If the sign-up itself had failed, no other module would ever hear of it (AC-2).

**Journey 2 — errors.** A receiving module fails to process an event because of a temporary problem; it is retried and the change lands (AC-3). If the same event is delivered twice, the second copy changes nothing (AC-4). If an event keeps failing, after a limited number of attempts it is set aside — marked as failed, kept in the database, logged with its business identifiers (AC-5, AC-6) — and everything else keeps flowing (AC-7). Re-driving it is manual work outside this story.

**Journey 3 — access follows membership.** The group owner removes a member (`DELETE /management-groups/{id}/members/{memberId}` — F-1). Within a bounded time (AC-12) the removed person gets, for every Resources call on that group's data, exactly what a never-member gets today (AC-8). Nothing the person created in the group is deleted (AC-13). Membership events applied late or out of order never restore access the person no longer has (AC-14), and a person removed and added again gets access back (AC-15).

**Residual risk accepted by the owner.** If a removal event is parked (AC-5), the removed person keeps access until someone acts manually; the log entry (AC-6) is the only signal. The ADR states this (AC-11).

**Regression.** The three event-driven behaviours visible today keep working (AC-9); they now happen after background delivery, bounded by the delivery window; a user acting inside the window gets today's response for a not-yet-known user or group.

**User-visible messages.** None new. AC-8 and AC-9 reuse today's responses.

## Owner decisions taken in session A (journaled)

1. Failing events: retry, then park (marked failed, kept, logged). Not forever, not delete.
2. If member removal is not propagated to Resources today, 017 adds it.
3. A removed member gets exactly today's never-member response.
4. Accepted from the critics: premortem-1 (all calls), premortem-4 (data stays), premortem-5 (ordering, re-add), scope-1 (precondition, see note 8).
5. Parked removal: upper bound for normal delivery + identifying log data + residual risk stated in the ADR.
6. Members removed before 017: out of scope, consequence named (development data only).
7. Delivery window: today's response, no UI change.
8. Versioning: behaviour in ACs, mechanism as the owner's preferred direction for discovery (note 12).
9. jsonb read models: by default part of 017; discovery evaluates (note 13).

## Notes for discovery

Unverified claims — from the GitHub epic #48 text (written 2026-09-21, before stories 015 and 016) and from earlier owner conversations. None of them is a fact for this story; each must be confirmed or refuted in the code:

1. Outbox/Inbox infrastructure exists in `Shared.Infrastructure/Messaging/Outbox/` and every module registers it, but it is globally switched off (`outbox.enabled = false` in the Bootstrapper `appsettings.json`); with it off, no inbox/outbox services are registered. F-2 confirms only that inbox and outbox tables exist in all three modules.
2. Events currently go through an in-memory channel; the background dispatcher catches a handler exception, logs it and drops the message (no retry, no dead-letter).
3. Events are published after `SaveChangesAsync`, outside the transaction, in every publishing handler (the epic says 9 places — likely stale).
4. Events carry no identifier; message id / correlation id live only in an in-memory registry; handlers are idempotent only by accident (upsert / find-or-return).
5. A unit of work and a transactional command-handler decorator exist, but handlers save through their data provider; an earlier security review (story 015) noted that the transactional decorator is not applied to module handlers because of DI registration order (transactional decorators are added before modules register).
6. Owner's earlier intent (story 015, DEC-7): one global `SaveChanges` at the end of the request, events written in the same transaction, a background worker dispatching them. Do not add call-order tests for publishing.
7. Security review of story 013 (warning F2): Resources authorization relies only on event-fed copies; a lost `GroupMemberRemoved` keeps access forever. F-2 shows no removal event at all in the generated core surface — confirm whether a member removal reaches Resources today (owner decision: if not, 017 adds it).
8. **Precondition (scope-1, accepted).** Before writing the spec, record what a signed-in non-member gets today from each of the 10 Resources calls (F-1). If non-members are not blocked today at all, STOP and return to the owner (D-1) — do not invent an access rule and do not silently drop AC-8.
9. `specs/010-group-resources-management/contracts/shared-events.md` describes outbox and idempotent redelivery as if they existed — align it or note it.
10. The availability epic (#8, story #12, task #32) assumes "outbox off" — name the follow-up for whoever shapes those stories (scope-4).
11. Retry count, back-off, the delivery window (AC-9) and the removal upper bound (AC-12) are discovery decisions; write the numbers into the spec.
12. **Owner's preferred mechanism for AC-4/AC-14/AC-15 — to be discussed with the owner and critiqued, not taken as given.** Each read model (event-fed copy) carries a `Version`; an incoming event with version ≤ the copy's version does nothing, a higher version updates, a missing record is created. Questions discovery must answer before planning: (a) "missing record → create" conflicts with deleting a copy on removal — a late "added" event would recreate access; does removal need a tombstone (record kept, marked removed, with its version)? (b) remove → re-add: the re-add must carry a higher version than the removal; does the source keep a monotonic counter across delete/re-create? (c) what is versioned — the whole group, or the group+user membership — so that events of different members do not reject each other? (d) versions protect read-model copies, but handlers with effects beyond a copy still need inbox deduplication by event identity — both are needed? (e) where the version comes from at the publisher (entity column, per the owner).
13. **jsonb read models — owner's default: part of 017, may be wrong; discovery evaluates.** Check today's storage of the read-model copies; present pros and cons to the owner (generic copy pattern reusable by Availability vs. indexing of the group+user access check on every Resources call, loss of typed columns/keys, and a migration of existing copy tables in every module — a D-1 decision). If discovery concludes it is not needed for the ACs, return it to the owner as a split proposal rather than dropping it silently.
14. **Ordering of work (scope-3, accepted as guidance).** Plan AC-1..AC-7, AC-9..AC-11 so they can be delivered and accepted independently of the membership-removal path (AC-8, AC-12..AC-15).
