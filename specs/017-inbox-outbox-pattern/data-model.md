# Data model — 017 Reliable integration events

All shapes in this document are production data shapes. They are created in the skeleton step. Each module gets one migration, written by the developer (constitution VI).

## Shared (Shared.Infrastructure / Shared.Abstractions)

### OutboxMessage (existing entity, one table per module schema)
| Field | Type | Change |
|---|---|---|
| Id | uuid PK | unchanged; = message id (event identity, ASM-6) |
| CorrelationId, UserId, Name, Type, Data, TraceId, CreatedAt | as today | unchanged |
| SentAt | timestamp null | **meaning changes to "completed"**: set when every receiving module has processed or parked the event |

Index: `(SentAt, CreatedAt)`, used by the processor query (new).

### InboxMessage (existing entity, one table per module schema)
| Field | Type | Change |
|---|---|---|
| Id | uuid PK | message id (existing) |
| Name | text | existing |
| ReceivedAt | timestamp | existing (first attempt) |
| ProcessedAt | timestamp null | existing; set in the same transaction as the handler effect |
| Attempts | int, default 0 | **new** |
| LastError | text null | **new**; message of the last exception |
| NextAttemptAt | timestamp null | **new**; earliest time of the next try (back-off) |
| FailedAt | timestamp null | **new**; set on the 5th failure (parked); never cleaned up |

Every module DbContext maps both entities, so the change produces a migration in **Users, ManagementGroups and Resources** (DEC-1).

States per receiver: `pending` (no row, or Attempts < 5 with no ProcessedAt/FailedAt) → `processed` (ProcessedAt set) or `parked` (FailedAt set). Both `processed` and `parked` are terminal.

### OutboxOptions (configuration)
New: `MaxAttempts` = 5 and `Backoff` = [1 s, 2 s, 4 s, 8 s]. Existing: `Enabled` (now `true`), `Interval` (1 s), `StartDelay` (5 s), and the cleanup intervals.

### ReadModel<TData> (new, generic)
| Field | Type | Rule |
|---|---|---|
| Id | uuid PK | id of the copied thing (user id / group id); a reference, not generated (constitution X) |
| Version | bigint | version of the last applied event |
| Data | jsonb | TData = the content carried by the events |

The type is abstract. Each module declares its copy as an `internal sealed` subclass (`UserReadModel : ReadModel<UserData>`, `GroupReadModel : ReadModel<GroupState>`) with `internal static Upsert(TEvent)` (constitution IX). Behaviour: `Upsert(TEvent)` creates the copy from an event. `Apply(TEvent)` replaces `Version` and `Data` only if `event.Version > Version`; otherwise it changes nothing.

### IReadModelEvent<TData> (Shared.Abstractions, new)
`ReadModelId`, `Version`, `Data`. It is implemented by the events that feed a copy.

### Event contracts (Shared.Abstractions) — see `contracts/events.md`

## ManagementGroups (schema `management_groups`)

- **ManagementGroup**: new column `Version` bigint, not null, default 0. Create sets it to 1; add member, remove member and delete raise it by 1.
- **User copy**: the old table `user_read_models` (Id, Email) is **dropped** at the end of phase B (tasks T034/T035). The new table, under a new name (e.g. `user_copies`, fixed in the skeleton), is `ReadModel<UserData>` (Id, Version, Data jsonb `{ "Email": "…" }`), created empty (DEC-7). It has a unique expression index on `lower("Data"->>'Email')` (raw SQL in the migration). E-mails are stored lower-cased as today (F-3).

## Resources (schema `resources`)

- **Group copy**: the old table `group_read_models` (Id, OwnerId) is **dropped** at the end of phase B. The new table, under a new name (e.g. `group_copies`), is `ReadModel<GroupState>` (Id = group id, Version, Data jsonb `{ "OwnerId": "…", "MemberIds": ["…"], "Deleted": false }`), created empty (DEC-7).
- **group_member_read_models**: **dropped** (DEC-5). Membership lives in `GroupState.MemberIds`.
- Access rule: owner = `!Data.Deleted && Data.OwnerId == caller`; member = `!Data.Deleted && Data.MemberIds.Contains(caller)`. A deleted copy is treated as a missing copy (ASM-13).

## Users (schema `users`)
Only the inbox and outbox shape changes listed above.

## State transitions — group copy in Resources
```
(none) --event v1..n--> copy(v=n)              create from any first event
copy(v) --event w>v--> copy(w, state of event)  apply
copy(v) --event w<=v--> copy(v)                 ignore (late / duplicate)
copy(Deleted=true) behaves as (none) for access checks; it is only replaced by a higher version, which never exists after delete
```
