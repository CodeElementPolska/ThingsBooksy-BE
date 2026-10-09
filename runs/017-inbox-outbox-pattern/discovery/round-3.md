# Round 3 — 2026-10-09

## Research
code-researchers F-7..F-10: every use of the copies in production and tests (F-7); EF/Npgsql setup - Npgsql 10.0.0-rc.2, no jsonb mapping, no concurrency tokens, migration lists, migrations applied at startup (F-8); test infrastructure - one Testcontainers Postgres per test assembly, Respawn per test, per-class WaitUntil (~6 s), no restart, no log capture, no failure injection (F-9); ManagementGroups model - owner is only OwnerId (not a member row), Restore/Update publish nothing, no concurrency guard, no member limit (F-10).
New assumptions ASM-12..ASM-19 (deleted copy == missing copy; pessimistic group-row lock for counter + snapshot; additive event fields with Version + state; PK load + in-memory access check; cleanup skips parked rows; test seams; test-code impact list).

## Asked (AskUserQuestion toolu_01Vx3SzcJNpbN1kNp3vKLBYQ)
1. DEC-7 existing copies in development databases → **Drop and start empty** (against the recommendation "Convert existing copies").

## What changed
- Migrations create the new ReadModel<T> tables empty and drop the old copy tables; no data conversion step.
- Consequence written into spec out-of-scope: after 017 an existing development database must be reset (existing groups have no Resources copy, existing users cannot be added by e-mail until they sign up again); the story's out-of-scope line about members removed before 017 keeping access becomes moot (their copies are dropped).
- No open decisions. Discovery moves to writing spec.md.
