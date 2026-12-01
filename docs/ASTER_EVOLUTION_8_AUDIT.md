# ASTER Evolution 8.0 — Phase 0 Audit

**Audit date:** 2026-12-01  
**Repository:** https://github.com/v4deeqclaude-ui/ASTER-AI-Workstation  
**Working branch:** `feature/aster-evolution-8.0`  
**Audit base:** `4050318365a5641fa7c3b2b13a586d6c65c6f6ce` (`feature/aster-evolution-7-baseline-1.0`)  
**Scope:** read-only inspection of the remote GitHub repository, source tree, project files, tests, workflow configuration, and latest baseline CI. No local Windows machine or local checkout was accessed.

## 1. Git and repository safety

- Repository is public and writable by the connected GitHub identity.
- Default branch is `main`, currently at `245abedd90c394e9a6dab0b5446d37e1acb4f466`.
- The WPF/.NET development line is `feature/aster-evolution-7-baseline-1.0`, at `4050318365a5641fa7c3b2b13a586d6c65c6f6ce`.
- A separate branch, `feature/aster-evolution-8.0`, has been created from that exact baseline.
- `main` was not changed. No existing branch was rewritten or deleted.
- GitHub reports the repository permissions as admin/maintain/push for the connected identity. Branch protection is not enabled on the inspected `main` ref; treat branch isolation as an operational safeguard, not a server-enforced rule.

## 2. Repository shape

The audited baseline contains 149 tracked files. The current desktop application is a Windows WPF solution targeting .NET 10:
- `ASTER.Workstation.App`: WPF UI and most current application/AI services.
- `ASTER.Workstation.Core`: core contracts, models, and application paths.
- `ASTER.Workstation.Data`: SQLite database and repositories.
- `ASTER.Workstation.Projects`: project scanning/context.
- `services/ASTER.Connect`: separate ASP.NET Core GitHub App pairing service.
- `windows-wpf/tests/ASTER.Workstation.Intelligence.Tests`: intelligence/application tests.
- `services/ASTER.Connect.Tests`: connector security tests.

The root README and default branch still represent an earlier project stage; the active WPF line must remain the source of truth for Evolution 8 work. Do not merge unrelated feature branches wholesale.

## 3. Existing implementation inventory

Source files present on the audited baseline include:
- Intent analysis, reasoning, inference routing, response-quality guards, and logic verification.
- Ollama chat, installed-model discovery, connection monitoring, auto-start, embeddings, model lifecycle, and a shared serialized model-request slot.
- Resource/performance intelligence and model-selection logic.
- Memory service, memory curation, conversation context, and adaptive learning.
- Task planning, dependency planning/storage, task execution, and action verification.
- Skills runtime, tool relevance, MCP runtime, Streamable HTTP client, MCP server selection, and secret storage.
- GitHub OAuth/device flow and GitHub workspace.
- Unity and Blender project-context/workspace components.
- FL Studio connector and music workspace.
- ASTER Connect service and encrypted pairing storage/security tests.

This is an inventory of source code, not proof that each component has been manually verified against the user's installed desktop applications or live local services.

## 4. Model routing and resource findings

- `AsterModelSelectionService` discovers installed Ollama models and caches the catalog for 30 seconds.
- Automatic selection is currently Qwen-family-specific; it does not yet provide a general task-role catalog for Coding, Creative, Vision, and Multimodal workloads.
- Current memory guardrails are 6.5 GiB for the fast profile and 11 GiB for the deep profile.
- The configured default model is `qwen3:1.7b`; the configured fast model is `qwen3.5:4b`; the configured deep model is `qwen3.5:9b`.
- The deep model is not part of the five installed models reported in the user's previous Ollama inventory. Model selection checks installation before choosing optional fast/deep candidates.
- `AsterInferenceRouter` currently selects Qwen3 thinking/output profiles from deterministic intent and text markers. It is not a benchmark-driven or general provider router.
- `AsterResourceIntelligenceService` serializes model requests through one process-wide slot.
- `AsterModelLifecycleService` is deliberately conservative: it tracks models managed by ASTER and only unloads a previous ASTER-managed model when automatic unload is explicitly enabled. It does not unload arbitrary models loaded outside ASTER.

The user's historical hardware snapshot is Windows 11, Intel Core i5-1240P, 16 GB RAM, and Intel Iris Xe. It is not a live reading. No new model downloads or local model operations were performed.

## 5. Autonomous execution and integrations

Task planning and execution-ledger source code already exists, including dependency/state concepts and verification/approval statuses. The next implementation review must trace all side-effecting tool paths and ensure they pass through one permission boundary.

GitHub OAuth in the desktop app and ASTER Connect are separate mechanisms. ASTER Connect's current health response explicitly states that GitHub App installation infrastructure exists, but pairing completion, account binding, token exchange, and repository access are not enabled. Do not label the GitHub App Connect path as complete. The desktop OAuth flow is a separate capability and must be tested independently.

Unity, Blender, and FL Studio components exist in source. Their real-world editor/DAW workflows remain unverified in this remote-only audit.

## 6. Studio gaps

The audited tree does not contain complete standalone backends for:
- ASTER Image Studio;
- ASTER Video Studio;
- ASTER Audio Studio.

General creative intelligence or menu/prompt-preparation UI is not equivalent to a working studio backend. These modules need separate provider/backend contracts, task queues, progress/cancellation, file lifecycle, resource guards, and end-to-end tests. Technology choices must account for the user's 16 GB RAM / Intel Iris Xe class hardware and licensing.

## 7. CI and test baseline

The latest baseline workflow run inspected:
- Workflow: Build ASTER WPF, FL Studio, Unity, and Blender Workbenches.
- Run: [46600832690](https://github.com/v4deeqclaude-ui/ASTER-AI-Workstation/actions/runs/46600832690)
- Commit: `4050318365a5641fa7c3b2b13a586d6c65c6f6ce`
- Conclusion: SUCCESS.

The workflow restores .NET dependencies, validates two PowerShell scripts, runs ASTER Connect security tests and ASTER intelligence tests, publishes self-contained Windows x64 outputs, verifies ASTER Connect bundling, and uploads artifacts.

CI success does not prove runtime behavior with the user's Ollama instance, Windows installation, Unity Editor, Blender, or FL Studio. No test suite was executed by this audit itself.

## 8. Priority risks and implementation order

1. Preserve the active WPF line; do not use `main` as the development base.
2. Keep the new Evolution 8 work isolated in `feature/aster-evolution-8.0`.
3. Strengthen reliability and tests around current model selection/lifecycle before expanding model features.
4. Introduce a single task-role model catalog/router without duplicating existing Ollama services.
5. Trace side effects through a central permission/approval boundary.
6. Make task execution resumable and independently verifiable.
7. Complete and accurately label GitHub integration paths.
8. Add Image, Video, and Audio Studio backends as independent, testable modules.
9. Keep CI validation distinct from manual target-machine validation.

## 9. Evidence limitations

This audit used GitHub repository content and Actions metadata only. It did not:
- inspect a local Git working tree;
- run .NET build or tests locally;
- launch ASTER on Windows;
- call the user's local Ollama API;
- inspect current live RAM/CPU/GPU usage;
- install packages or models;
- test Unity, Blender, or FL Studio interactively.

These checks remain required before marking the relevant capabilities VERIFIED.
