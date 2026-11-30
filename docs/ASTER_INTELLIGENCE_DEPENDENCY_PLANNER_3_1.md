# ASTER 3.1 — Dependency-aware task planning

## Implemented in this increment

This increment extends the existing local task ledger. It does not replace AsterTaskPlanner, AsterTaskExecutionService, the reasoning service, or the conversation context service.

### Dependency graph

- Added a deterministic directed-graph planner with explicit edges from a dependent step to its prerequisite.
- Validates positive and unique step positions, missing nodes, self-dependencies, duplicate edges, and cycles.
- Calculates all currently ready steps, not only the first one. Independent steps can be ready at the same time.
- A prerequisite is satisfied only when its status is Completed. Skipped, Failed, Blocked, and verification-pending states do not satisfy a dependency.
- Explicit plan annotations use [зависит от: нет] for an independent step and [зависит от: 1, 2] for prerequisites.
- If the model omits dependency annotations, the parser uses a conservative sequential chain rather than assuming that all steps are independent.

### Local persistence and compatibility

- Dependency edges and a graph-version marker are stored in the existing local SQLite database.
- The graph is scoped to a task; separate tasks cannot share or overwrite each other's dependencies.
- Existing databases receive additive CREATE TABLE IF NOT EXISTS schema additions. Existing task rows and memory data are not rewritten.
- Legacy tasks without a graph marker are interpreted conservatively as sequential plans.
- An explicit graph with zero edges is distinguishable from a legacy plan and means that all its steps are independent.

### Verification safeguards

- A step cannot be marked Completed through the task ledger while its prerequisites remain unresolved.
- A tool response that claims verification for an out-of-order step is retained as RESPONSE_RECEIVED, not accepted as a completed result.
- VerifyActionAsync and final task completion are checked against the dependency graph.
- A dependency-blocked step does not become ready merely because the model or a tool returned text.

### Conversation integration

- Chat task plans are saved together with their dependency graph.
- The active task context supplied to the model includes ready step positions and unresolved prerequisites.
- The task planner now asks the model to declare dependencies explicitly and to identify independent steps.

## Validation

Automated tests cover independent and dependent steps, readiness recalculation, skipped prerequisites, cycle and invalid-edge detection, duplicate entries, dependency extraction, conservative fallback, persistence across database reopen, task isolation, legacy-plan compatibility, and prevention of premature step completion.

GitHub Actions remains the authoritative build/test validation. A green run verifies the CI build and tests, not actual execution against the user's local applications.

## Known integration boundary

The current MCP flow obtains the model's tool calls and executes them before the final natural-language plan is saved to the local task ledger. The dependency graph therefore governs persisted plan state, readiness context, result verification, and completion checks, but it does not yet provide a complete pre-execution gate for every tool call in the same model response.

A full pre-execution gate requires a separate plan-first / execute-second orchestration flow, plus a reliable mapping between each tool call and a specific plan step. This must be implemented and tested before ASTER 3.1 can claim that no dependent external action can ever be launched early.

No user build was installed, no Windows or Ollama settings were changed, and no user data was accessed or moved to the cloud.