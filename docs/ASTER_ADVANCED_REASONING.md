# ASTER Advanced Reasoning 1.0

## Purpose

Advanced Reasoning 1.0 adds a compact, deterministic task contract for the local Qwen model. It supplements the intent analyzer and task planner without replacing them.

## Analysis

For each request, the reasoning service identifies:

- the current goal, including the previous substantive request for a short follow-up;
- explicit constraints and preservation requirements;
- whether the request needs a multi-step plan;
- whether actions require observable verification;
- whether the wording signals a potentially destructive or external action that needs confirmation.

## Prompt behavior

The system prompt receives a concise reasoning contract. It instructs ASTER to:

- preserve explicit user constraints;
- distinguish confirmed facts from assumptions;
- plan dependencies and completion criteria for complex tasks;
- verify observable outcomes;
- continue independent safe work when another part is blocked;
- require the existing confirmation path before potentially irreversible or external actions;
- provide concise conclusions without exposing internal chain-of-thought.

The reasoning service supplies guidance only. It does not execute tools or bypass MCP and application-level approval checks.

## Privacy and performance

- All analysis runs locally in the application.
- No additional model or cloud service is required.
- The service uses lightweight text rules and reuses the existing intent analyzer and task planner.

## Validation

Unit tests cover explicit constraints, destructive-action flags, multi-step recognition, short follow-up context, and simple-answer behavior.
