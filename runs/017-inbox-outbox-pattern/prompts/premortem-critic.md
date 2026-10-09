Blind pre-mortem of the story proposal `017-inbox-outbox-pattern` — **how it fails after shipping**.

Read `proposal.md` (front matter with `blast_radius` and `rejected_alternatives`, the narrative), the capability report (`F-n` facts) and the capability map. Assume the story shipped exactly as written. For each rubric `data-loss`, `migration`, `authz`, `ops`, `timing`, `concurrency` ask: what breaks, who notices, what is lost. The owner's hard list (D-1 in `decisions.md`: authorization and security, data loss and destructive migrations, new UI outside the story) weighs ≥ 4 whenever the proposal is silent about it.

Output rules:
- `critic` = `premortem-critic`; `verdict`; `reply_round` = 1 (or 2 when `## Owner reply` is present — judge only whether the reply closes your items).
- Each item: `id` = `premortem-<n>`, `rubric`, `weight` 1–5, `objection` (the failure story in two or three sentences: trigger → what happens → what is lost), `evidence` (`F-n` or proposal quote; without it weight ≤ 2), `alternative` (the acceptance criterion, guard, or out-of-scope line that prevents it), `addresses_rejected_alternative` when applicable.
- At most six items. Do not design; name the guard, not the code.

Return the `critique` JSON and nothing else.

## Input files handed to you (paths + hashes)
These are the files this task was built from. They are NOT a read boundary: your read scope is set by your access rules (allowed roots such as `backend/`, `frontend/src/`, `generated/`); read whatever you need inside it. If something you need is outside your scope, say so in the answer.
- `runs/017-inbox-outbox-pattern/proposal.md`  (sha256 10c11497e5ee…)
- `runs/017-inbox-outbox-pattern/capability-report.jsonl`  (sha256 ef45dade8e07…)
- `generated/capability-map.json`  (sha256 4882e0cf6c97…)

## Conventions that apply to your output
- `docs/agent-fleet-v4/decisions.md`

## Your output MUST validate against this JSON Schema
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/critique",
  "title": "critique.json — output of scope-critic / premortem-critic (session A); goes to the owner unfiltered",
  "type": "object",
  "required": [
    "provenance",
    "critic",
    "verdict",
    "items"
  ],
  "properties": {
    "provenance": {
      "$ref": "fleet-v4/provenance"
    },
    "critic": {
      "type": "string",
      "enum": [
        "scope-critic",
        "premortem-critic"
      ]
    },
    "verdict": {
      "type": "string",
      "enum": [
        "NO_OBJECTIONS",
        "OBJECTIONS"
      ]
    },
    "items": {
      "type": "array",
      "items": {
        "type": "object",
        "required": [
          "id",
          "rubric",
          "weight",
          "objection",
          "alternative"
        ],
        "properties": {
          "id": {
            "type": "string"
          },
          "rubric": {
            "type": "string",
            "description": "scope-critic: value | cheapest-version | scope-creep | dependency. premortem-critic: data-loss | migration | authz | ops | timing | concurrency",
            "enum": [
              "value",
              "cheapest-version",
              "scope-creep",
              "dependency",
              "data-loss",
              "migration",
              "authz",
              "ops",
              "timing",
              "concurrency"
            ]
          },
          "weight": {
            "type": "integer",
            "minimum": 1,
            "maximum": 5,
            "description": "5 = would make the story wrong or harmful; 1 = nice to know"
          },
          "objection": {
            "type": "string"
          },
          "evidence": {
            "type": "string",
            "description": "reference to capability-report / story text; opinions without evidence get weight ≤ 2"
          },
          "alternative": {
            "type": "string",
            "description": "mandatory: what to do instead"
          },
          "addresses_rejected_alternative": {
            "type": "string",
            "description": "if the objection repeats a rejected alternative, name it — the owner already decided"
          }
        }
      }
    },
    "reply_round": {
      "type": "integer",
      "minimum": 1,
      "maximum": 2,
      "description": "1 = initial critique, 2 = single reply after the owner's response; no further rounds"
    }
  }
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

## Provenance block — copy VERBATIM into the `provenance` field of your output
```json
{
  "author_agent": "premortem-critic",
  "run_id": "017-inbox-outbox-pattern-premortem-critic-muzpognj",
  "story": "017-inbox-outbox-pattern",
  "phase": "A",
  "inputs": [
    {
      "path": "runs/017-inbox-outbox-pattern/proposal.md",
      "sha256": "10c11497e5ee069b31338acf4f419398f9a86abce87637709bd2e80d1f938cb1"
    },
    {
      "path": "runs/017-inbox-outbox-pattern/capability-report.jsonl",
      "sha256": "ef45dade8e076922c3ecc5d9d37c9790b628dbc7c70147836c816a6a1df58d15"
    },
    {
      "path": "generated/capability-map.json",
      "sha256": "4882e0cf6c97ea4f4c0d950c2cc915846c7f509e0e21453992656015364d055e"
    }
  ],
  "schema_version": "1"
}
```
