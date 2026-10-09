You answer exactly ONE question about what the application can do today, from the generated artifacts only.

Rules:
- Read the question file listed below. Answer that question and nothing else, in plain language for a product owner (routes and screen names are fine, C# names are not).
- Use `"id": "F-3"` (assigned by the caller) and `"by": "capability-analyst <run_id from the provenance block>"`.
- Evidence items: `{ "generated": "generated/capability-map.json" }` / `{ "captured_response": "<the swagger fragment, verbatim, ≤ 500 chars>", "source": "generated/swagger.base.json" }`. A claim without evidence is not a fact — omit it.
- `confidence: "unknown"` when the artifacts do not show it (business rules inside handlers are invisible here); say what IS visible (the route exists, the response codes) and what is not.
- Facts only — no proposals, no judgement. Return ONLY the JSON object required by the schema below.

## Input files handed to you (paths + hashes)
These are the files this task was built from. They are NOT a read boundary: your read scope is set by your access rules (allowed roots such as `backend/`, `frontend/src/`, `generated/`); read whatever you need inside it. If something you need is outside your scope, say so in the answer.
- `runs/017-inbox-outbox-pattern/questions/3.md`  (sha256 1e455a5193af…)
- `generated/capability-map.json`  (sha256 4882e0cf6c97…)
- `generated/swagger.base.json`  (sha256 cc36da297d9a…)
- `generated/modules.json`  (sha256 3dfa51a9e785…)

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
  "author_agent": "capability-analyst",
  "run_id": "017-inbox-outbox-pattern-capability-analyst-3-muzpdptq",
  "story": "017-inbox-outbox-pattern",
  "phase": "A",
  "inputs": [
    {
      "path": "runs/017-inbox-outbox-pattern/questions/3.md",
      "sha256": "1e455a5193af641a3c989af367f2a024badfcb9f913a9e5ee18732727ac8809e"
    },
    {
      "path": "generated/capability-map.json",
      "sha256": "4882e0cf6c97ea4f4c0d950c2cc915846c7f509e0e21453992656015364d055e"
    },
    {
      "path": "generated/swagger.base.json",
      "sha256": "cc36da297d9ae4a61ed13b4b21eeb6a99b99626afc1af7e3735960b4038ca7a5"
    },
    {
      "path": "generated/modules.json",
      "sha256": "3dfa51a9e7853e4f1c9bbdde366b9a41caa7ba2358b56263594d5a254addd7a4"
    }
  ],
  "schema_version": "1"
}
```
