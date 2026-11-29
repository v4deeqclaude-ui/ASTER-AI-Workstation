# ASTER Autonomous Task Engine 1.0

## Purpose

This stage adds a persistent local task ledger to ASTER. It builds on the intent analyzer, task planner, advanced reasoning contract, local SQLite memory store, MCP runtime, and direct FL Studio command path.

## What it does

- Creates a task record for requests that need planning, execution, or verification.
- Stores the original goal and up to five plan steps extracted from the assistant's response.
- Uses a conservative single-goal fallback when the response does not contain a reliable numbered or bulleted plan.
- Tracks MCP tool calls and their observed outcomes: response received, unverified, failed, or not executed.
- Tracks direct FL Studio commands as sent but unverified; it does not claim that the application state changed.
- Shows the latest task state in the chat workspace and restores it when the workspace is reopened.
- Persists task runs, steps, and action history in the existing local SQLite database.
- Keeps the existing per-tool approval prompt and MCP server launch approval.

## Status semantics

- `Planning`: ASTER is preparing the plan.
- `PlanReady`: a plan was saved; execution is not claimed.
- `AwaitingVerification`: a tool responded or an action was sent, but the resulting application state has not been independently confirmed.
- `AwaitingApproval`: the user declined or has not granted the required permission.
- `Blocked`: a tool reported a failure.
- `Failed`: the task could not proceed because the request/model operation failed.

A tool response is not treated as proof that a file, project, or external application was changed successfully.

## Safe retry policy

A single retry is permitted only for transient transport failures on clearly read-only MCP tools (for example, list/read/search/status operations). Tools containing write or side-effect verbs are never automatically replayed. User cancellation is never retried.

## Privacy and compatibility

- Task data is stored locally in the existing SQLite database.
- Tool arguments and raw tool payloads are not copied into the task ledger.
- Task goals, plan steps, and action summaries are screened for sensitive markers before local persistence; suspicious text is replaced with a neutral redaction note.
- Database changes are additive and use `CREATE TABLE IF NOT EXISTS`.
- Existing chat history, memory, Ollama settings, MCP approval, and FL Studio command routing remain in place.
- No additional model, cloud service, installer, or system-level change is required.

## Current boundary

This is the execution-tracking foundation, not a claim that every connected desktop application can already be controlled autonomously. Actual operations remain limited to the currently implemented FL Studio bridge and configured, user-approved MCP tools. Unity and Blender capabilities are developed in their respective integration stages.

## Validation

Automated tests cover plan extraction, safe read-only retry classification, and honest progress-state wording. Windows CI validates compilation, intelligence tests, connector security tests, and Windows x64 publishing.
