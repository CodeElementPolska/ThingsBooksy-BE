Phase **C2 — acceptance tests (blind pass)** for story `017-inbox-outbox-pattern`, module `ManagementGroups`.

The skeleton exists (entities, EF configuration, contract records) but NO behaviour: the tests you write must compile and must FAIL. Write the acceptance tests for every `AC-n` of the story (see `story.md` front matter and the `**AC-n**` scenarios in `spec.md`), plus the test infrastructure they need.

Scope of this phase (take the matching tasks from `tasks.md` regardless of the phase heading they sit under):
- test infrastructure: factories for new entities (use `Create(...)` signatures from `generated/core-surface.json`), test-client methods for the endpoints in the contract, shared helpers such as a recording `IMessageBroker` decorator registered in `ThingsBooksyWebAppFactory`;
- one or more test classes per user story; each test tagged `[Trait("AC", "AC-n")]`; existing tests whose expectations the story changes are rewritten (with the AC tag) — say which in `notes`.

Rules:
- Arrange via EF + factories, Act via HTTP, Assert via EF re-read (`IgnoreQueryFilters()`) and recorded events. Never seed through the API.
- Assert exact user-visible messages when the AC spells them out; assert status codes; assert DB state after the act.
- Every test must fail for the right reason. Build the test projects: `dotnet build backend/src/Modules/ManagementGroups/ThingsBooksy.Modules.ManagementGroups.IntegrationTests` (and `backend/src/Shared/ThingsBooksy.Shared.IntegrationTests` if you changed it). Then run `dotnet test backend/src/Modules/ManagementGroups/ThingsBooksy.Modules.ManagementGroups.IntegrationTests --filter "AC=AC-3|…"` for your AC ids and confirm they FAIL (report counts in `notes`).
- If an AC cannot be encoded as a test (ambiguous, contradicts the contract or the type surface), return `status: BLOCKED_ON_DECISION` with a D-2 question; do not invent semantics.

Return the `result` JSON: `tasks_completed` (test tasks), `files_changed`, `assumptions` (anything you had to choose — e.g. a factory default), `local_checks.build`.

## Input files handed to you (paths + hashes)
These are the files this task was built from. They are NOT a read boundary: your read scope is set by your access rules (allowed roots such as `backend/`, `frontend/src/`, `generated/`); read whatever you need inside it. If something you need is outside your scope, say so in the answer.
- `runs/017-inbox-outbox-pattern/story.md`  (sha256 61996d391da3…)
- `specs/017-inbox-outbox-pattern/spec.md`  (sha256 546103d62bab…)
- `specs/017-inbox-outbox-pattern/tasks.md`  (sha256 86b0a1b5add9…)
- `runs/017-inbox-outbox-pattern/contract-next.json`  (sha256 bd9c229cadca…)
- `runs/017-inbox-outbox-pattern/discovery/decisions.jsonl`  (sha256 42bc84fb3d52…)
- `generated/core-surface.json`  (sha256 b0a766185db5…)
- `generated/capability-map.json`  (sha256 4882e0cf6c97…)

## Conventions that apply to your output
- `.specify/memory/constitution.md`
- `.claude/conventions/integration-test-infrastructure.md`
- `.claude/conventions/integration-test-naming.md`

## Your output MUST validate against this JSON Schema
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/result",
  "title": "result.json — output of every writer (be-writer, fe-writer, test-designer). The conductor script branches on `status`.",
  "type": "object",
  "required": [
    "provenance",
    "status",
    "tasks_completed",
    "files_changed",
    "assumptions",
    "decisions_needed"
  ],
  "properties": {
    "provenance": {
      "$ref": "fleet-v4/provenance"
    },
    "status": {
      "type": "string",
      "enum": [
        "DONE",
        "BLOCKED_ON_DECISION",
        "DISPUTE",
        "DISPUTE_TEST",
        "FAILED"
      ],
      "description": "DONE = all assigned tasks done and local checks green. BLOCKED_ON_DECISION = cannot proceed without an owner decision (decisions_needed non-empty). DISPUTE = disagrees with a review finding (dispute filled). DISPUTE_TEST = an acceptance test contradicts the spec (dispute filled, test_id set). FAILED = could not complete (error)."
    },
    "tasks_completed": {
      "type": "array",
      "items": {
        "type": "string",
        "pattern": "^T[0-9]+$"
      },
      "description": "script ticks these in tasks.md after the gate is green"
    },
    "tasks_remaining": {
      "type": "array",
      "items": {
        "type": "string",
        "pattern": "^T[0-9]+$"
      }
    },
    "files_changed": {
      "type": "array",
      "items": {
        "type": "string"
      },
      "description": "must all be inside the agent's write-allow roots — verified by script against git diff"
    },
    "assumptions": {
      "type": "array",
      "items": {
        "$ref": "fleet-v4/assumption"
      },
      "description": "every default the writer chose; hard_list=true here fails DoD"
    },
    "decisions_needed": {
      "type": "array",
      "items": {
        "$ref": "fleet-v4/decision"
      },
      "description": "non-empty ⇒ status must be BLOCKED_ON_DECISION"
    },
    "dispute": {
      "type": "object",
      "required": [
        "target_id",
        "argument",
        "rule_ref"
      ],
      "properties": {
        "target_id": {
          "type": "string",
          "description": "finding id (DISPUTE) or test id (DISPUTE_TEST)"
        },
        "argument": {
          "type": "string"
        },
        "rule_ref": {
          "type": "string",
          "description": "AC-id / convention file#section / constitution article the writer relies on"
        },
        "evidence": {
          "type": "string"
        }
      }
    },
    "local_checks": {
      "type": "object",
      "properties": {
        "build": {
          "type": "string",
          "enum": [
            "PASSED",
            "FAILED",
            "SKIPPED"
          ]
        },
        "unit_tests": {
          "type": "string",
          "enum": [
            "PASSED",
            "FAILED",
            "SKIPPED"
          ]
        },
        "format": {
          "type": "string",
          "enum": [
            "PASSED",
            "FAILED",
            "SKIPPED"
          ]
        }
      }
    },
    "schema_changes": {
      "type": "string",
      "enum": [
        "NONE",
        "ADDITIVE",
        "DESTRUCTIVE"
      ],
      "description": "be-writer in C3a; DESTRUCTIVE ⇒ conductor opens G2b"
    },
    "error": {
      "type": "string"
    }
  },
  "allOf": [
    {
      "if": {
        "properties": {
          "status": {
            "const": "BLOCKED_ON_DECISION"
          }
        }
      },
      "then": {
        "properties": {
          "decisions_needed": {
            "minItems": 1
          }
        }
      }
    },
    {
      "if": {
        "properties": {
          "status": {
            "enum": [
              "DISPUTE",
              "DISPUTE_TEST"
            ]
          }
        }
      },
      "then": {
        "required": [
          "dispute"
        ]
      }
    },
    {
      "if": {
        "properties": {
          "status": {
            "const": "FAILED"
          }
        }
      },
      "then": {
        "required": [
          "error"
        ]
      }
    }
  ]
}
```

### Referenced schema `fleet-v4/provenance` (items of the fields that `$ref` it must have this shape)
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/provenance",
  "title": "Provenance header — common to every agent-produced artifact",
  "type": "object",
  "required": [
    "author_agent",
    "run_id",
    "story",
    "inputs"
  ],
  "properties": {
    "author_agent": {
      "type": "string",
      "description": "agent_type that produced the artifact (as seen by hooks)"
    },
    "agent_id": {
      "type": "string"
    },
    "run_id": {
      "type": "string",
      "description": "workflow run id or session id"
    },
    "story": {
      "type": "string",
      "pattern": "^[0-9]{3}-[a-z0-9-]+$",
      "description": "NNN-slug (SpecKit branch/dir name)"
    },
    "phase": {
      "type": "string",
      "enum": [
        "A",
        "B",
        "C1",
        "C2",
        "C3a",
        "C3b",
        "C4",
        "C4b",
        "C5",
        "C6"
      ]
    },
    "inputs": {
      "type": "array",
      "description": "Every file the agent was given. A consumer script rejects the artifact if any input hash changed since.",
      "items": {
        "type": "object",
        "required": [
          "path",
          "sha256"
        ],
        "properties": {
          "path": {
            "type": "string"
          },
          "sha256": {
            "type": "string",
            "pattern": "^[a-f0-9]{64}$"
          }
        }
      }
    },
    "schema_version": {
      "type": "string",
      "default": "1"
    }
  }
}
```

### Referenced schema `fleet-v4/assumption` (items of the fields that `$ref` it must have this shape)
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/assumption",
  "title": "One entry of assumptions.jsonl — buckets ZAŁÓŻ and NIE PYTAJ (D-2). Everything an agent did NOT ask about.",
  "type": "object",
  "required": [
    "id",
    "made_by",
    "statement",
    "bucket",
    "score"
  ],
  "properties": {
    "id": {
      "type": "string",
      "pattern": "^ASM-[A-Z]*[0-9]+$",
      "description": "ASM-<n> in discovery; delivery agents prefix a letter to avoid collisions (ASM-W1 writer, ASM-T1 tester)"
    },
    "made_by": {
      "type": "string"
    },
    "phase": {
      "type": "string"
    },
    "statement": {
      "type": "string",
      "description": "one sentence: what was assumed"
    },
    "bucket": {
      "type": "string",
      "enum": [
        "ASSUME",
        "NO_ASK"
      ],
      "description": "ASSUME = sensible default chosen, owner may veto; NO_ASK = answer exists in code/docs"
    },
    "status": {
      "type": "string",
      "enum": [
        "ACTIVE",
        "WITHDRAWN"
      ],
      "default": "ACTIVE",
      "description": "WITHDRAWN when the story is rescoped and the assumption no longer applies (keep the row: it is history)"
    },
    "withdrawn_reason": {
      "type": "string"
    },
    "score": {
      "type": "object",
      "description": "the rubric answers, visible so the triage can be audited",
      "required": [
        "hard_list",
        "reversible_cheaply",
        "visible_effect",
        "has_recommendation"
      ],
      "properties": {
        "hard_list": {
          "type": "boolean",
          "description": "touches a D-1 category ⇒ MUST have been a decision; DoD grep fails the run if true here"
        },
        "hard_list_category": {
          "type": "string",
          "enum": [
            "authz-security",
            "data-migration",
            "new-ui"
          ]
        },
        "reversible_cheaply": {
          "type": "boolean",
          "description": "single-file change, no migration, no contract change"
        },
        "visible_effect": {
          "type": "boolean",
          "description": "options differ in something a user or another module can observe"
        },
        "has_recommendation": {
          "type": "boolean"
        }
      }
    },
    "default_chosen": {
      "type": "string"
    },
    "rationale": {
      "type": "string"
    },
    "evidence": {
      "type": "string",
      "description": "required when bucket = NO_ASK (file:line or captured response)"
    },
    "consequence_if_wrong": {
      "type": "string"
    },
    "veto": {
      "type": "object",
      "description": "written only by script when the owner overrides",
      "required": [
        "answer_ref",
        "replacement_decision_id"
      ],
      "properties": {
        "answer_ref": {
          "type": "string"
        },
        "replacement_decision_id": {
          "type": "string",
          "pattern": "^DEC-[0-9]+$"
        }
      }
    }
  },
  "allOf": [
    {
      "if": {
        "properties": {
          "bucket": {
            "const": "NO_ASK"
          }
        }
      },
      "then": {
        "required": [
          "evidence"
        ]
      }
    },
    {
      "if": {
        "properties": {
          "bucket": {
            "const": "ASSUME"
          }
        }
      },
      "then": {
        "required": [
          "default_chosen",
          "rationale",
          "consequence_if_wrong"
        ]
      }
    }
  ]
}
```

### Referenced schema `fleet-v4/decision` (items of the fields that `$ref` it must have this shape)
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/decision",
  "title": "One entry of runs/<story>/discovery/decisions.jsonl — bucket ZAPYTAJ (D-2)",
  "type": "object",
  "required": [
    "id",
    "question",
    "context",
    "options",
    "recommendation",
    "argument_against",
    "consequences",
    "status"
  ],
  "properties": {
    "id": {
      "type": "string",
      "pattern": "^DEC-[0-9]+$"
    },
    "asked_by": {
      "type": "string",
      "description": "agent_type that raised it (dev-analyst, be-writer…)"
    },
    "phase": {
      "type": "string"
    },
    "hard_list_category": {
      "type": "string",
      "enum": [
        "authz-security",
        "data-migration",
        "new-ui"
      ],
      "description": "D-1 categories. Present ⇒ the decision can never be defaulted; DoD fails without decided_by=owner"
    },
    "question": {
      "type": "string",
      "description": "one sentence, plain language"
    },
    "context": {
      "type": "string",
      "description": "why this matters, for someone who has not read the code"
    },
    "code_says": {
      "type": "array",
      "description": "what the code/docs already establish, with evidence",
      "items": {
        "type": "object",
        "required": [
          "claim",
          "evidence"
        ],
        "properties": {
          "claim": {
            "type": "string"
          },
          "evidence": {
            "type": "string",
            "description": "file:line or captured response"
          }
        }
      }
    },
    "options": {
      "type": "array",
      "minItems": 2,
      "items": {
        "type": "object",
        "required": [
          "label",
          "consequences"
        ],
        "properties": {
          "label": {
            "type": "string"
          },
          "consequences": {
            "type": "string"
          }
        }
      }
    },
    "recommendation": {
      "type": "string",
      "description": "label of the recommended option + argument"
    },
    "argument_against": {
      "type": "string",
      "description": "the strongest argument AGAINST the recommendation (anti-anchoring, mandatory)"
    },
    "consequences": {
      "type": "string",
      "description": "what changes downstream once decided (spec, contract, tests)"
    },
    "status": {
      "type": "string",
      "enum": [
        "OPEN",
        "DECIDED",
        "WITHDRAWN"
      ]
    },
    "chosen": {
      "type": "string"
    },
    "decided_by": {
      "type": "string",
      "enum": [
        "owner"
      ],
      "description": "ONLY a script may write this field, from owner-answers.jsonl"
    },
    "answer_ref": {
      "type": "string",
      "description": "tool_use_id (AskUserQuestion) or prompt_id (typed answer) in owner-answers.jsonl"
    },
    "decided_at": {
      "type": "string",
      "format": "date-time"
    }
  },
  "allOf": [
    {
      "if": {
        "properties": {
          "status": {
            "const": "DECIDED"
          }
        }
      },
      "then": {
        "required": [
          "chosen",
          "decided_by",
          "answer_ref",
          "decided_at"
        ]
      }
    }
  ]
}
```

## Provenance block — copy VERBATIM into the `provenance` field of your output
```json
{
  "author_agent": "test-designer",
  "run_id": "017-inbox-outbox-pattern-test-designer-mg-mv102f3t",
  "story": "017-inbox-outbox-pattern",
  "phase": "C2",
  "inputs": [
    {
      "path": "runs/017-inbox-outbox-pattern/story.md",
      "sha256": "61996d391da399db289d8c1cdf1754b4aee115d277efe4eba220bed89ad335e3"
    },
    {
      "path": "specs/017-inbox-outbox-pattern/spec.md",
      "sha256": "546103d62babead0e370f5353d1a009c985efac541b06e39b888ea173aa3d4e7"
    },
    {
      "path": "specs/017-inbox-outbox-pattern/tasks.md",
      "sha256": "86b0a1b5add928d0448d0bc947a1a44c023cf9c7c3306a1252823f2ceacfbab5"
    },
    {
      "path": "runs/017-inbox-outbox-pattern/contract-next.json",
      "sha256": "bd9c229cadca128165212735d16856ddcdf0b9c031f24b4daf313fd1fd7efa79"
    },
    {
      "path": "runs/017-inbox-outbox-pattern/discovery/decisions.jsonl",
      "sha256": "42bc84fb3d520f23f0d63dad94dff11f4ec0639089131f6997defb4889af4203"
    },
    {
      "path": "generated/core-surface.json",
      "sha256": "b0a766185db53554ee5a5ba08f5f3aafb9ebf495ff4050f9f2578128c7563218"
    },
    {
      "path": "generated/capability-map.json",
      "sha256": "4882e0cf6c97ea4f4c0d950c2cc915846c7f509e0e21453992656015364d055e"
    }
  ],
  "schema_version": "1"
}
```
