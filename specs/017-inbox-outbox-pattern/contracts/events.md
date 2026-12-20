# Integration event contracts — 017

**HTTP contract**: no change. No endpoint is added, removed or changed, and response codes, bodies and messages stay as they are (spec FR-012). Because of that, `runs/017-inbox-outbox-pattern/contract-delta.overlay.json` contains no actions.

**In-process event contracts** (`backend/src/Shared/ThingsBooksy.Shared.Abstractions/Events/**`). Every change is additive. The publishers and the receivers are in this repository only.

| Event | Today (F-2) | After 017 | Receivers |
|---|---|---|---|
| `UserSignedUp` | `(Guid UserId, string Email)` | `(Guid UserId, string Email, long Version = 1, UserData Data)` and implements `IReadModelEvent<UserData>` | ManagementGroups (user copy) |
| `GroupCreated` | `(Guid GroupId, Guid OwnerId)` | `+ long Version, GroupState Data` and implements `IReadModelEvent<GroupState>`; Version = 1, MemberIds = [] | Resources (group copy) |
| `GroupMemberAdded` | `(Guid GroupId, Guid UserId)` | `+ long Version, GroupState Data` and implements `IReadModelEvent<GroupState>` | Resources |
| `GroupMemberRemoved` | `(Guid GroupId, Guid UserId)` | `+ long Version, GroupState Data` and implements `IReadModelEvent<GroupState>` | Resources |
| `GroupDeleted` | `(Guid GroupId)` | `+ long Version, GroupState Data (Deleted = true)` and implements `IReadModelEvent<GroupState>` | Resources (copy plus the existing cascade: soft-delete instances, hard-delete schemas) |
| `GroupRestored` | did not exist | **new** `(Guid GroupId)` `+ long Version, GroupState Data (Deleted = false)` and implements `IReadModelEvent<GroupState>` (AC-16) | Resources (group copy) |
| `ResourceSchemaCreatedEvent`, `ResourceSchemaDeletedEvent`, `ResourceInstanceCreatedEvent`, `ResourceInstanceDeletedEvent` | unchanged | unchanged | none (they are completed without delivery, ASM-9) |

New shared records:
- `UserData(string Email)`
- `GroupState(Guid OwnerId, IReadOnlyList<Guid> MemberIds, bool Deleted)`. `MemberIds` holds the non-owner members. The owner is only `OwnerId` (ASM-12).
- `IReadModelEvent<TData> { Guid ReadModelId; long Version; TData Data; }`

**Delivery guarantee** (ADR-003): at-least-once delivery. The effect is applied once per receiving module, either through the inbox by message id or through the version of the copy. An event older than the copy never overwrites it. An event that fails 5 times is parked: it is kept, logged and not retried.

**Event identity**: the message id (GUID v7) assigned at publish and stored as the outbox row id. It is not a field of the event records (ASM-6).
