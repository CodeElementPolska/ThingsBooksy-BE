**Epic:** #48 Niezawodna komunikacja między modułami — Outbox/Inbox jako standard każdego modułu

## Why

Modules learn about each other's changes only through integration events (sign-up, group created, member added). Today an event can be lost — on a handler error or a restart between saving the data and publishing — and nothing ever repairs it. The most serious consequence is authorization: Resources decides who may use a group's resources from its own copy of group membership, so a lost or never-delivered member removal leaves a removed person with access indefinitely. The owner wants delivery to be reliable (at-least-once, processed once, never applied out of order) in every module before the availability epic builds another module on event-fed copies.

## Acceptance criteria

- **AC-1** Given a change in one module that produces an integration event for another module (for example a user signs up), when the application stops after the change is saved and before the other module has processed the event, and is then started again, then after the restart the other module processes the event and shows the change (for example the new user can be added to a group by e-mail)
- **AC-2** Given a change in one module that would produce an integration event, when saving the change fails and nothing is stored, then no event is delivered to any other module
- **AC-3** Given an event whose handling in the receiving module fails on the first attempt and succeeds on a later one, when delivery is retried, then the receiving module applies the change exactly as if the first attempt had succeeded
- **AC-4** Given the same event (same event identity) that reaches the same receiving module twice, when the receiving module gets the second copy, then its data looks exactly as after the first copy (the effect is applied once)
- **AC-5** Given an event whose handling fails on every attempt, when the retry limit set by discovery is reached, then the event is marked as failed and stays stored; it is neither deleted nor retried any more
- **AC-6** Given an event that has just been marked as failed (AC-5), when it is marked, then an error is written to the application log naming the event type, the receiving module, the reason of the last failure and the event's business identifiers (for a membership event: the group id and the user id)
- **AC-7** Given an event marked as failed in one receiving module (AC-5), when further events arrive for that and for other modules, then they are delivered and processed normally
- **AC-8** _(removed member)_ Given a member of a group who could use the group's resources, and the group owner has removed that member from the group, when the removal has been delivered to Resources and the removed person makes any Resources call on that group's data (list, read, create, update or delete of schemas and instances, including the instance list called without a group filter), then each call gives exactly the response that a signed-in user who has never been a member of that group receives today for the same call
- **AC-9** Given the three event-driven behaviours of today (a signed-up user can be added to a group by e-mail; a created group can get resource schemas; an added member can use the group's resources) (F-2), when they are performed after this story, then each gives the same result as before this story at the latest after the delivery window fixed in the spec; a user acting inside that window gets the response the application gives today for a not-yet-known user or group, unchanged
- **AC-10** Given every environment configuration shipped in the repository, when the application starts with it, then reliable delivery is switched on; no shipped configuration runs with it switched off
- **AC-11** Given the story is finished, when the architecture decision records are read, then one record describes the delivery guarantee (at-least-once, effect once, no out-of-order overwrite), the retry-then-park rule, and states plainly that a parked member removal means the removed person keeps access until someone acts manually — a residual risk the owner accepted
- **AC-12** _(removed member)_ Given normal operation (no failing events) and the group owner removes a member, when the upper bound of seconds fixed in the spec has passed since the removal, then the removed person gets the responses described in AC-8
- **AC-13** _(member)_ Given a group whose schemas and instances include some created or owned by a member who is then removed, when the removal has been delivered to Resources, then every schema and instance of the group is unchanged and still visible to the remaining members; nothing is deleted
- **AC-14** Given two membership changes for the same person in the same group, where the event of the earlier change is delivered to Resources after the event of the later one, when both have been delivered, then the person's access in Resources matches their latest membership state in ManagementGroups
- **AC-15** _(member)_ Given a person who was removed from a group and then added to the same group again, when both changes have been delivered to Resources, then the person can use the group's resources like any other member

## Out of scope

- External message broker (RabbitMQ, Kafka) — delivery stays in-process, only the guarantee changes
- Reconciliation or backfill of data already lost before this story (for Availability separately: #32)
- Members removed from a group before this story keep their access in Resources; owner decision: only development databases exist, no one-off alignment
- Manual re-drive of failed events, and any endpoint or screen that lists or shows failed or pending events (F-3: none exists today)
- Alerts or monitoring beyond the log entry of AC-6
- Any frontend change for the delivery window (AC-9) — the user gets today's response, no new message
- Story 2 of epic #48: Outbox/Inbox as a mandatory module standard (constitution, convention, scaffold-module, architecture-guard check)
- New events other than what AC-8, AC-14 and AC-15 need to propagate membership changes to Resources
- Any change of who may remove a member from a group

## Rejected alternatives

- **Retry a failing event forever** — Owner decision: one poisoned event would load the system in a loop and could block the events behind it
- **Retry a failing event a few times, then delete it** — Owner decision: the event disappears — exactly the loss this story removes
- **Propagating a member removal to Resources as a separate story** — Owner decision: AC-8 is the only effect a user feels; if discovery finds removal is not propagated today, 017 adds it
- **A new, dedicated response or message for a removed member** — Owner decision: a removed member gets exactly what a never-member gets today; no new wording to invent
- **Both stories of epic #48 in one story** — Too big for one pass; enforcing the standard (story 2) has no value until the mechanism works
- **Story 2 (enforced module standard) first** — It would enforce a mechanism that is switched off; new modules would be forced onto something not yet proven
- **A separate spike / ADR story before implementation** — Discovery (session B) does the research and decisions; the ADR is an outcome of this story (AC-11)
- **Manual re-drive of parked events inside 017 (scope-2 / premortem-2)** — Owner decision: an upper bound for normal delivery (AC-12), identifying log data (AC-6) and an explicit residual risk in the ADR (AC-11) are enough for now
- **Selling the story as reliability only, without the authorization claim (scope-2)** — Owner decision: access following membership is the reason for the story; the residual risk is stated instead
- **One-off alignment of Resources membership copies for members removed before 017 (premortem-3)** — Owner decision: only development databases exist; the consequence is named in out_of_scope
- **A frontend 'try again in a moment' message for the delivery window (premortem-6)** — Owner decision: new UI outside the story; today's response is kept
- **Event versioning written as an acceptance criterion** — Owner decision: ACs state the behaviour (AC-4, AC-14, AC-15); versioning is the owner's preferred mechanism for discovery to evaluate and critique
- **Leaving read-model storage (jsonb) out of 017** — Owner decision: storing read models as jsonb is by default part of 017; discovery evaluates it and may argue against it

## Blast radius

Modules: Users, ManagementGroups, Resources; contract: false, authz: true, schema: true, UI: false

<sub>Shaped by the fleet (session A) against capability map `4882e0cf6c97…`; story id `017-inbox-outbox-pattern`; critiques: runs/017-inbox-outbox-pattern/critique/scope-critic.json, runs/017-inbox-outbox-pattern/critique/premortem-critic.json. Tasks live in `specs/017-inbox-outbox-pattern/tasks.md` (D-6).</sub>
