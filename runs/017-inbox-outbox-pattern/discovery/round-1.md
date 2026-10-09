# Round 1 — 2026-10-09

## Research
impact-analyst (F-0, returned as F-1 — id collision, stored as F-0 like in 016) and code-researchers F-1..F-6 (raw JSON in `raw/`).
Key facts: precondition note 8 holds (non-members get 403 everywhere — F-5); GroupMemberRemoved already exists and reaches Resources (F-4, refutes note 7); every publisher saves then publishes outside a transaction (F-2); the existing outbox/inbox is off and, if switched on, is still not atomic, marks rows sent too early, resolves an empty module name for Shared.Abstractions events and has no attempt/park state (F-0, F-1); transactional command decorator does not wrap module handlers (F-2, likely); copies have no version/tombstone (F-3, F-4); AC-13 holds by construction (only owners write, owner cannot be removed — F-5, F-4).
Assumptions ASM-1..ASM-11 recorded (to be shown to the owner as one batch before G2).

## Asked (AskUserQuestion toolu_018Coo135gSYJA2bQPWQNgbU)
1. DEC-1 size (fleet TOO_BIG rule: schema changes in 3 modules) → **One story, two phases (Recommended)**. Phase A = AC-1..AC-7, AC-9..AC-11; phase B = AC-8, AC-12..AC-15.
2. DEC-2 transaction shape → **Outbox in module transaction (Recommended)** (supersedes 015 DEC-7 intent of a global SaveChanges).
3. DEC-3 ordering → **Group counter + tombstone (Recommended)**.
4. DEC-4 jsonb → owner answered in free text: "jsonb in 017 → read models must be generic: `ReadModel<T>` where T is e.g. `UserReadModelData`; ReadModel has Id, Version and TData; TData is the content of the read model's event, stored as jsonb." Not an option label → restated for confirmation in round 2.

## What changed
- 017 stays one story; tasks.md will have two phases with separate acceptance checkpoints.
- jsonb read models are IN scope (pending confirmation) with the owner's generic shape.
- New questions opened: DEC-5 (single-Id ReadModel<T> vs the two-id membership key), DEC-6 (retry limit, back-off, AC-9 window, AC-12 bound).
- Fleet defects noticed: impact-analyst fact-id collision (2nd occurrence); decide.js `--question` needs the full exact question text (no prefix/index), cumbersome for multi-question rounds.
