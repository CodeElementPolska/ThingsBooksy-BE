# Round 4 — 2026-10-09 (no owner question)

## Work
- spec.md, plan.md (research, data-model, contracts/events.md, quickstart) and tasks.md written; contract overlay is a no-op (`$.info` restated) because contract-compose rejects an empty actions array; `contract-next.json` equals the base apart from x-fleet.
- /speckit-clarify run as lint: one gap - AC-9 named "today's response for a not-yet-known user or group" without the exact responses. Resolved as a fact (question 11 → F-11), not an owner question: 404 user_not_found / 400 resources_domain "Group not found." / 403 resources_forbidden. spec.md AC-9 and the deleted-group edge case now quote them.
- Consistency fix: old copy tables are dropped only at the end of phase B (tasks T034/T035, migrations regenerated per constitution VI); new copy tables get new names. plan.md and data-model.md aligned.

## What changed
- No decision opened or changed. Discovery produced one new fact (F-11).

## /speckit-analyze (lint) - findings fixed by dev-analyst in its own artifacts
- Constitution IX: a generic ReadModel<TData> in Shared with an `internal static Upsert` would be unreachable from module Core. Fixed: abstract generic in Shared + `internal sealed` module subclasses with `internal static Upsert(TEvent)` (research R3, data-model, plan IX row, tasks T004/T007/T008). Owner shape kept (every copy is a ReadModel<T>).
- Red-first weakness: "no access" assertions (AC-8, AC-12, AC-14a) can pass trivially before behaviour because production still reads the old copy tables. Fixed: positive control before the removal (T022, T023).
- T032 claimed AC-14/AC-15 green before access checks (T033) exist. Fixed: T032 asserts copy state via EF; AC-14/AC-15 move to T033.
- Remaining LOW: terms "parked" / "set aside" / "marked as failed" are used as synonyms (spec glossary: parked = marked as failed, AC-5).

## G2
- Owner accepted the G2 package (AskUserQuestion toolu_011Ub59dQ8AGED4sV8Bkv82A); `decide.js --gate G2 --status PASSED`. Status: C1 NOT_STARTED.
