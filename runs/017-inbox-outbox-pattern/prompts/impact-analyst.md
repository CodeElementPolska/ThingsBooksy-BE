Map the impact of the story described in the input files on the current codebase.

Produce ONE JSON object of the `fact` schema whose `claim` is a structured summary, and put every individual finding into `evidence` entries. Use this ordering inside `claim` (plain text, one line per item, prefix each with its tag):
- `MODULE:` module name — touched / crossed-boundary
- `ENTITY:` existing entity or read model affected (from core-surface)
- `ENDPOINT:` existing endpoint affected (method + route from capability-map)
- `SCREEN:` existing Angular route/component affected
- `EVENT:` existing event / IModuleClient contract involved, or "new contract needed" (fact: none exists)
- `SCHEMA:` "likely change" / "no change" with the reason
- `BLOCKED_BY:` missing prerequisite (story id, feature, contract) or "none"
- `RISK:` factual risk (data loss path, authorization gap, timing) with evidence

Set `confidence` to the lowest confidence among your claims. If the story cannot be mapped (too vague, contradicts the capability map), say so in `claim` with `confidence: "unknown"` — that is a valid outcome and triggers a return to the business session.

## Input files handed to you (paths + hashes)
These are the files this task was built from. They are NOT a read boundary: your read scope is set by your access rules (allowed roots such as `backend/`, `frontend/src/`, `generated/`); read whatever you need inside it. If something you need is outside your scope, say so in the answer.
- `runs/017-inbox-outbox-pattern/story.md`  (sha256 61996d391da3…)
- `generated/capability-map.json`  (sha256 4882e0cf6c97…)
- `generated/core-surface.json`  (sha256 78f92a5c6efb…)
- `generated/swagger.base.json`  (sha256 cc36da297d9a…)

## Conventions that apply to your output
- `.specify/memory/constitution.md`

## Your output MUST validate against this JSON Schema
```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "$id": "fleet-v4/fact",
  "title": "One entry of facts.jsonl — output of code-researcher / capability-analyst; every claim about existing behaviour needs evidence",
  "type": "object",
  "required": [
    "id",
    "claim",
    "evidence",
    "confidence",
    "by"
  ],
  "properties": {
    "id": {
      "type": "string",
      "pattern": "^F-[0-9]+$"
    },
    "question": {
      "type": "string",
      "description": "the single question the researcher was asked"
    },
    "claim": {
      "type": "string"
    },
    "evidence": {
      "type": "array",
      "minItems": 1,
      "items": {
        "oneOf": [
          {
            "type": "object",
            "required": [
              "file",
              "line"
            ],
            "properties": {
              "file": {
                "type": "string"
              },
              "line": {
                "type": "integer",
                "minimum": 1
              },
              "excerpt": {
                "type": "string",
                "maxLength": 500
              }
            }
          },
          {
            "type": "object",
            "required": [
              "captured_response"
            ],
            "properties": {
              "captured_response": {
                "type": "string",
                "description": "verbatim HTTP response / swagger fragment"
              },
              "source": {
                "type": "string"
              }
            }
          },
          {
            "type": "object",
            "required": [
              "generated"
            ],
            "properties": {
              "generated": {
                "type": "string",
                "description": "path in generated/ (capability-map, swagger.base, core-surface)"
              }
            }
          }
        ]
      }
    },
    "confidence": {
      "type": "string",
      "enum": [
        "certain",
        "likely",
        "unknown"
      ],
      "description": "unknown = 'I don't know' is a valid, expected answer"
    },
    "by": {
      "type": "string",
      "description": "agent_type + run_id"
    }
  }
}
```

## Provenance block — copy VERBATIM into the `provenance` field of your output
```json
{
  "author_agent": "impact-analyst",
  "run_id": "017-inbox-outbox-pattern-impact-analyst-mv0nxdw1",
  "story": "017-inbox-outbox-pattern",
  "phase": "B",
  "inputs": [
    {
      "path": "runs/017-inbox-outbox-pattern/story.md",
      "sha256": "61996d391da399db289d8c1cdf1754b4aee115d277efe4eba220bed89ad335e3"
    },
    {
      "path": "generated/capability-map.json",
      "sha256": "4882e0cf6c97ea4f4c0d950c2cc915846c7f509e0e21453992656015364d055e"
    },
    {
      "path": "generated/core-surface.json",
      "sha256": "78f92a5c6efb1279d9e1e6929d32b55576a4af4c0aeda5e3abc1ae9d8ec78201"
    },
    {
      "path": "generated/swagger.base.json",
      "sha256": "cc36da297d9ae4a61ed13b4b21eeb6a99b99626afc1af7e3735960b4038ca7a5"
    }
  ],
  "schema_version": "1"
}
```
