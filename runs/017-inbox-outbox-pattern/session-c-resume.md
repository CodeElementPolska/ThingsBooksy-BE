# Session C resume point — 017-inbox-outbox-pattern

Written 2026-10-09 by the conductor of the first session-C run, which stopped at T010 because of context compaction. A new session reads this file together with `session-c-prompt.md`.

## Done

- T001: 016 labels renamed to `016/AC-n`. Committed in e529240.
- T002: `Shared.Tests.Unit` and `ManagementGroups.Tests.Unit` created. Committed in e529240.
- ACL widened for be-writer (DEC-8, DEC-11). Committed in 4cb5681.
- DEC-8..DEC-11 are DECIDED in `discovery/decisions.jsonl`.
- `baseline.json` is set to e529240.
- C3a skeleton, T003–T008, uncommitted. Three be-writer passes (shared, mg, res) are DONE. Their `impl/*/result.json` files are validated and journaled.
- T009: a NOTE in the journal records the justification for the 4 skeleton-check violations (Shared.Infrastructure data shapes).
- T010: the owner generated three migrations. All are additive, and no old copy table is dropped. They are uncommitted.
  - Users `20261009113053_ReliableIntegrationEvents`
  - ManagementGroups `20261009113124_ReliableIntegrationEvents`. It contains hand-added raw SQL for the unique index `IX_user_copies_Data_Email` on `lower("Data"->>'Email')`; the conductor verified the SQL.
  - Resources `20261009113408_ReliableIntegrationEvents`

## Next steps (T010 checkpoint → G2b)

1. Refresh core-surface: `dotnet test backend/src/Shared/ThingsBooksy.Shared.IntegrationTests --filter Category=Tooling`.
2. Run `node tools/fleet/migration-check.js --story 017-inbox-outbox-pattern`. The raw `Sql(` will probably make it REVIEW or DESTRUCTIVE.
3. Ask G2b with AskUserQuestion, naming the migration sha8. Then run `node tools/fleet/decide.js --story 017-inbox-outbox-pattern --gate G2b --status PASSED|REJECTED --answer-ref latest`.
4. Run the full tests: `dotnet test backend/ThingsBooksy.slnx`. All existing tests must be green. Before the migrations, MG returned 500s, most likely because the `Version` column was missing.
5. Show the changes and ask for a commit of skeleton + migrations; commit only with the owner's yes. Tick T003–T010 with `tick-tasks.js` once gate is GREEN.
6. Continue with C2: test-designer T011–T023, then red-first T024, and so on, per `session-c-prompt.md`.

## Fleet defects to propose for tools/fleet/README.md at the end

- The be-writer ACL had no Shared.Infrastructure, Tests.Unit or ADR/specs paths, and nothing caught this before session C. The test-designer ACL also lacks write access to Tests.Unit (needed for T011+ unit tests). Check this before C2.
- The HANDOFF 016 relabel (`016/AC-n`) was not done before 017 session B.
- skeleton-check has no allowance for shared entity/options shapes in Shared.Infrastructure.
- be-writer cannot run `dotnet ef migrations has-pending-model-changes`, which T007 asks for.
- The subagent hand-back carries no token counts; they come only from the task notification.
- The migration command in CLAUDE.md and the runbook has no `--context`. With three DbContexts visible from the Bootstrapper, it fails with "More than one DbContext was found". The command must include `--context <Module>DbContext`.
- The dotnet-ef tools are 9.0.10 while the runtime is 10.0.0. This produces a warning only, but the tool manifest should be updated.
