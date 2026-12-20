# CLAUDE.md — ThingsBooksy

Modular Monolith (.NET 10 backend + Angular 21 frontend, single deployable). This file is an **index**, not a rulebook. Authoritative rules live in the linked files.

---

## Quick navigation

- **Architecture rules** → `.specify/memory/constitution.md`
- **Backend conventions** → `.claude/conventions/*.md` (table below)
- **Frontend conventions** → `.claude/conventions/angular-*.md` (table below)
- **Agent fleet** → `docs/agent-fleet-v4/` (`HANDOFF.md` = entry point for a new session, `workflow.md` = design, `decisions.md` = owner decisions D-1…D-15, `runbook-delivery.md` = delivery procedure); scripts and defect journal in `tools/fleet/README.md`
- **Bootstrapper** → `backend/src/Bootstrapper/ThingsBooksy.Bootstrapper`
- **Shared contracts** → `backend/src/Shared/ThingsBooksy.Shared.Abstractions`

---

## Hard non-negotiable rules

1. **GUID v7 only** — `Guid.CreateVersion7()`. `Guid.NewGuid()` is forbidden.
2. **No direct cross-module references** — events via `IMessageBroker`, queries via `IModuleClient`. Never query another module's DB.
3. **Tests required** — new business logic without tests does not merge.

All other rules (entity encapsulation, naming, DI pattern, schema isolation, etc.) live in `.claude/conventions/` and are authoritative there.

---

## Commands

### Backend
- Build: `dotnet build backend/ThingsBooksy.slnx`
- Run: `dotnet run --project backend/src/Bootstrapper/ThingsBooksy.Bootstrapper`
- Test all: `dotnet test backend/ThingsBooksy.slnx` (target a specific `.csproj` for faster feedback)
- Format: `dotnet format backend/ThingsBooksy.slnx` — also runs automatically on staged `.cs` files via Husky.NET pre-commit hook (`.husky/task-runner.json`). Run manually only when iterating mid-session before a commit.
- EF migration add: `dotnet ef migrations add {Name} --project backend/src/Modules/{Module}/{Module}.Migrations --startup-project backend/src/Bootstrapper/ThingsBooksy.Bootstrapper --context {Module}DbContext`. The main session creates, removes and regenerates migrations itself (owner, 2026-12-20); worker agents never do. It reads the generated `Up`/`Down` and runs the tests before committing. While the application is not deployed, migrations that lose data need no question (`tools/fleet/owner-policy.json`); say in the summary what they drop. Before the first deployment, set the policy back to asking.
- EF migration apply (dev only): `dotnet ef database update --project ... --startup-project ...` — integration tests apply migrations automatically via `ThingsBooksyWebAppFactory`; manual `database update` is needed only for local Docker DB.
- PowerShell scripts: call `powershell.exe -File ...` (`pwsh` is not on PATH in Git Bash).

### Frontend
- Install: `cd frontend && npm install`
- Dev server: `cd frontend && npm start` (localhost:4200)
- Build: `cd frontend && npm run build`
- Tests: `cd frontend && npm test`

### Docker
- `wsl docker compose up --build` (WSL prefix required on Windows). App: `localhost:8080`, Swagger: `localhost:8080/swagger`.

---

## Tech stack

.NET 10 / ASP.NET Core 10 / C# 13 · PostgreSQL 17 · EF Core 10 · JWT Bearer + AES-256 · Serilog · Swashbuckle · Solution: `.slnx` · Angular 21 (standalone, signals, Reactive Forms, Vitest) · Docker / WSL.

---

## Backend conventions

| File | Rule (one line) |
|---|---|
| `domain-entity-design.md` | Entity encapsulation: `private set`, private ctor, `Create`/`Upsert` factory, max 4 params |
| `naming-commands-queries-handlers-results.md` | PascalCase, full names, fixed suffixes, one class per file |
| `data-provider-pattern.md` | Handlers depend on `IXxxDataProvider`, never `DbContext`; `AddDataProviders` per module |
| `data-provider-query-syntax.md` | Parenthesized LINQ query syntax for joins/group by |
| `command-construction-in-endpoints.md` | Request DTO in `.Api/Requests/`; command constructed in endpoint, never bound from body |
| `minimal-api-endpoints.md` | Minimal API only; endpoints in `Expose()`; `/{module-name}/...` route prefix |
| `dispatcher-usage.md` | `IDispatcher.SendAsync` / `QueryAsync`; no MediatR |
| `ef-schema-isolation.md` | `HasDefaultSchema(lowercase_snake_case)` mandatory; never `"public"` |
| `internals-visible-to.md` | 4 `InternalsVisibleTo` per `.Core`: `.Api`, `.Migrations`, `.IntegrationTests`, `DynamicProxyGenAssembly2` |
| `integration-test-naming.md` | `{Action}{Entity}_{Condition}_{Result}` |
| `integration-test-infrastructure.md` | TestClient + per-entity Factory + IntegrationTestCollection per module |

---

## Frontend conventions

| File | Rule (one line) |
|---|---|
| `angular-folder-structure.md` | `core/`, `features/`, `shared/`, `src/app/api/`; `provideCore()` registers interceptors; lazy-load features |
| `angular-component-design.md` | Standalone, `inject()`, `signal()`, built-in control flow, `tb-` selector prefix |
| `angular-http-pattern.md` | Feature services return `Observable<T>`; `withFetch()` mandatory; interceptors for 401/500 |
| `angular-forms-pattern.md` | Reactive Forms, typed `FormControl<T>`, `nonNullable: true`, async validators via `timer(300) + first()` |
| `angular-styling.md` | SCSS + CSS custom properties in `_tokens.scss`; no `::ng-deep`, no hard-coded values, mobile-first |
| `angular-routing.md` | One `{feature}.routes.ts` per feature; export `{feature}Routes` (camelCase); lazy-load via `loadComponent`/`loadChildren`; max depth 2 |

---

## Talking to the owner: never a bare identifier

The owner does not remember ids. In everything the owner reads (chat, AskUserQuestion, summaries, resume files, reports, issue text, commit messages), never write a fleet id or status code alone. This covers DEC-, ASM-, AC-, FR-, SC-, US, T0nn, F-, R, D-, gates G1–G3, phases C1–C6 and statuses such as DISPUTE_TEST.

- Write `ID (what it is about, in plain words)`, in the language of the conversation: `DEC-14 (kto naprawia pomocnik testowy, który nie widzi usuniętych grup)`. Later in the same message use the words, not the id.
- Say what it means for the developer, not the category: "AC-14 (acceptance criterion)" is not enough.
- Take the text from the record's `title`; if there is none, read the record and summarise it. Never guess. If you cannot find it, say so.
- No ranges or lists of bare ids ("T025–T029"): say what the group does. Ids restart in every story, so name the story when it is not the current one.
- Every new decision or assumption gets a `title`.
- Machine-read text keeps the exact bare id: JSON id fields, command arguments, `[Trait("AC", …)]`, `[AC-n]`, `- [ ] Tnnn`, `rule_ref`. AskUserQuestion option labels stay identical to `options[].label`, and the question text identical to `question` in `decisions.jsonl`.

---

## Workflow

- **Small bugfixes / single-file changes:** edit directly. No SpecKit, no agent pipeline.
- **Features:** the agent fleet v4, three sessions per story, each started fresh from the repo root in PowerShell (not from inside a running Claude session):
  1. **Session A — business:** `claude --agent scrum` on the branch the story should grow from (normally `main`). Shapes the story with the owner, allocates `NNN-slug`, creates the branch and `runs/NNN-slug/story.md`, ends with gate G1 and the GitHub Story issue.
  2. **Session B — discovery:** `claude --agent dev-analyst` on the story branch. Facts from `code-researcher`/`impact-analyst`, owner decisions via `AskUserQuestion` + `tools/fleet/decide.js`, writes `specs/NNN-slug/` (spec, plan, tasks via `/speckit-plan` and `/speckit-tasks`; `/speckit-clarify` and `/speckit-analyze` only as lint; `/speckit-implement` is never used), ends with gate G2.
  3. **Session C — delivery:** a plain session acting as conductor by `docs/agent-fleet-v4/runbook-delivery.md` (phases C1–C6: skeleton → migration by the conductor → blind acceptance tests → behaviour → gate → sighted tests → review rounds → guards → DoD → G3). Agents get the PATH to a prompt built by `tools/fleet/prompt-builder.js`; scripts decide between phases; the owner decides only through `decide.js`; commits follow "Commits and pushes" below.
  Story id = `NNN-slug` = branch = `specs/NNN-slug/` = `runs/NNN-slug/`. `runs/` and `generated/` are committed (provenance). Never run `dotnet ef database update` from an agent.

---

## Commits and pushes

The main session (conductor or persona) commits and pushes to the **feature branch** on its own, without asking (owner, 2026-12-20).

- **Condition:** the work is verified as good. The backend builds and the tests for the changed area are green, or, inside a story, the current phase's exit condition in the runbook is met (blind acceptance tests are expected to be red). Docs-only changes need a read-through of the diff.
- **If it is not verified:** do not commit. Say what fails and leave the changes in the working tree.
- **Before each commit:** review `git status` and the diff; stage only files that belong to the change, no secrets.
- **Afterwards:** tell the owner in plain words what was committed and pushed, and the test result.
- **Never without the owner's explicit yes:** commit or push to `main`, merge, force-push, rewrite pushed history, delete branches.
- Worker agents never commit. The owner's gates (story, discovery package, final acceptance; migration only when `owner-policy.json` says to ask) still need the owner's answer.

---

## Pull request when the task is finished

When the whole task is finished, verified and pushed, the main session opens a pull request from the feature branch to `main` on its own, without asking (owner, 2026-12-20).

- **Finished means:** for a story, the owner has given the final acceptance (G3) and the closing commit is pushed; for work outside a story, everything the owner asked for is done and the tests are green. A checkpoint or WIP push in the middle of a task does not open a PR.
- **One PR per branch:** if an open PR already exists, use it and update its description.
- **Content:** title and description in English: what changes for the user of the app, main technical changes, test results, migrations to run, known follow-ups, and `Closes #<issue>` when the story has an issue. No bare ids.
- **The last line of the final chat message is the full PR link.**
- **Tool:** the GitHub MCP server (`create_pull_request`). If it is unavailable, say so plainly, do not claim the PR exists, and end with `https://github.com/CodeElementPolska/ThingsBooksy-BE/compare/main...<branch>?expand=1` plus the ready title and description.
- **Merging stays with the owner.**

---

## Testing policy

- Integration tests: EF Core, migrations, DB. Projects: `{Module}.IntegrationTests` under each module (Arrange = seed via EF + domain factories, Act = HTTP, Assert = re-read via EF).
- Unit tests: domain entities, value objects, handlers — target projects `{Module}.Tests.Unit`; **these projects do not exist yet** (empty directories only) and must be created before unit tests are written.
- Test-first for new features and business logic changes.
