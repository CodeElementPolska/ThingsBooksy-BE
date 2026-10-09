# Round 2 — 2026-10-09

## Asked (AskUserQuestion toolu_01Y4NfH8kLZ4XQSwEcqnni7F)
1. DEC-4 confirmation of the owner's free-text answer from round 1 → **jsonb in 017**: generic `ReadModel<T>` (Id, Version, Data as jsonb, Data = content of the read model's event) for the user copy in ManagementGroups and the group/membership copies in Resources; e-mail uniqueness and lookup kept via an index on the jsonb field.
2. DEC-5 membership key under a single-Id ReadModel<T> → **Group snapshot copy (Recommended)**: one copy per group in Resources, Id = GroupId, Version = group membership counter, Data = { OwnerId, MemberIds[], Deleted }; every group event carries version + current state; highest version wins; the separate membership table disappears.
3. DEC-6 numbers → **5 tries, 10 s (Recommended)**: 5 attempts per event per receiving module with waits 1, 2, 4, 8 s (park after ~15 s); AC-9 delivery window 10 s; AC-12 removal bound 10 s in normal operation.

## What changed
- DEC-3 (group counter + tombstone) is realised by DEC-5: the "tombstone" for a member is its absence from the highest-version snapshot; the group tombstone is `Deleted = true`.
- Event records GroupCreated, GroupMemberAdded, GroupMemberRemoved, GroupDeleted will carry Version + group state (contract change inside Shared.Abstractions; no HTTP contract change).
- No open decisions. Round 3 research launched (questions 7-10): every use of the copies (prod + tests), EF/Npgsql jsonb + concurrency + migrations, integration-test infrastructure (async waits, restart, log capture, failure injection), ManagementGroups group/member model for building snapshots.
