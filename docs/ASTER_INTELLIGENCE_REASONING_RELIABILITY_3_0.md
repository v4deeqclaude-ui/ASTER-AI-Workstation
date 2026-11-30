# ASTER Intelligence, Reasoning & Reliability Evolution 3.0

## Scope

This stage extends the existing intelligence stack. It does not replace the intent analyzer, task planner, reasoning/risk service, local memory, resource gate, or response-quality guard.

## Implemented in this branch

### Adaptive inference profiles
- Fast: Qwen3 thinking disabled, output budget 256 tokens.
- Balanced: Qwen3 thinking enabled, output budget 512 tokens for explanations and moderate comparisons.
- Deep: Qwen3 thinking enabled, output budget 1024 tokens for code, troubleshooting, multi-step plans and complex work.
- Non-Qwen3 models retain provider defaults for the thinking flag and use a conservative 512-token budget.
- The budget is sent through Ollama `options.num_predict`; the value is clamped to 64–4096.

These are routing and generation-budget profiles, not a claim that a small model has acquired new underlying knowledge or reasoning capacity.

### Final-answer recovery
- If Ollama returns an empty assistant content field, ASTER makes one bounded retry.
- The retry preserves the conversation, adds an instruction to return a user-facing final result, disables Qwen3 thinking, and increases the output budget to at least 768 tokens.
- No infinite retry loop is possible. Other Ollama errors keep their existing error and connection-recovery behavior.
- A second empty result is reported honestly; the original user message remains in local history.

### Deterministic numeric ratio verification
- The response-quality guard now checks explicit numeric ratio claims such as “6 is three times less than 12”.
- It flags a mismatch when exactly two positive numeric values occur in the same sentence as an explicit “N times more/less” claim and the numeric ratio does not match.
- This is intentionally conservative. It does not attempt unrestricted natural-language mathematics, infer missing quantities, or prove arbitrary logical arguments.
- Findings enter the existing bounded response-correction path; a correction is accepted only when the deterministic guard reports no remaining findings.

### Ollama process telemetry
- Resource sampling now includes the main Ollama process and common `ollama_llama_server` runner process names.
- It records aggregate working set and private memory separately, and counts runner processes.
- Private memory is a better non-overlapping process-level metric than summing working sets, which can include shared pages. It is still not a direct measurement of model-weight residency in GPU/CPU memory.
- GPU offload is not inferred from process memory and is not claimed by this change.

## Tests added or extended

- Correct and incorrect numeric ratio claims.
- Conservative behavior when a sentence has more than two numbers.
- Integration of arithmetic findings into the response-quality guard.
- Empty-answer retry classification and retry-history preservation.
- Fast, balanced and deep profile selection and token budgets.
- New resource snapshot fields.

## Validation boundaries

GitHub Actions is the authoritative build/test validation for this branch. A green CI run verifies compilation, unit tests and Windows x64 publishing in the CI environment only.

It does not prove:
- that the user's local Ollama model returns better answers;
- measured latency or RAM improvements on the user's PC;
- actual GPU offload on Intel Iris Xe;
- that every Russian mathematical formulation is detected by the conservative ratio checker.

A controlled repeat benchmark on the user's computer is still required after separate approval to download/install the new build. No local installation, Windows setting change, Ollama configuration change, or model download is part of this branch work.


### Mixed explanation-and-action safety classification
- The reasoning service no longer treats an explanatory opening (for example, “объясни” or “расскажи”) as sufficient proof that the entire request is informational.
- Pure how-to wording with infinitives such as “Объясни, как удалить старые записи?” remains informational.
- A request that also contains an explicit imperative command such as “...а затем удали файл” or “...затем опубликуй его” is classified as an action and enters the existing approval/risk checks.
- This is a conservative lexical guard, not a full natural-language parser. Ambiguous phrasing still requires model-independent review and tests.
- Regression tests cover both pure how-to questions and mixed explanation/action requests.
