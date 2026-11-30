# ASTER Ollama Intelligence & Performance Evolution 2.0 — implementation notes

## Implemented in this branch

### Adaptive Qwen3 thinking
- `AsterInferenceRouter` selects a deterministic `Fast` or `Deep` profile from the current request and its prior goal.
- Short social and ordinary requests use `think=false` for Qwen3.
- Multi-step, troubleshooting, comparison, planning, coding, and technical requests use `think=true`.
- Enabled MCP tool use selects the deep profile for Qwen3 tool selection.
- Other model families keep their own default unless a caller explicitly supplies a thinking value.
- The UI receives only `message.content`; the separate `message.thinking` field is not exposed as the answer.

### Ollama request lifetime and measurements
- Chat and MCP requests request `keep_alive=10m` so repeated requests can avoid unnecessary reloads.
- Internal Qwen3 maintenance requests default to the fast profile unless a caller explicitly requests deeper reasoning.
- Chat requests log queue wait, wall-clock request time, model load time, generated token count, Ollama-reported tokens/second, available physical RAM, memory load, and Ollama process working set.
- `AsterPerformanceManager` reads live Windows memory and Ollama process information without changing system settings. The startup resource profile now uses available physical RAM rather than the GC memory limit.
- Existing cancellation and bounded model-slot waiting remain in place.

### Faster memory preparation
- Ordinary chat continues to use lexical memory retrieval but no longer creates a semantic embedding for every multi-word message.
- Semantic embeddings remain enabled for explicit memory recall, follow-ups, active tasks, and non-chat project workspaces.
- Durable facts are persisted before generation without waiting for a separate embedding-model request. Their vectors can be backfilled later.
- The lightweight memory write now accepts a cancellation token.

### Local benchmark
`scripts/Measure-OllamaPerformance.ps1` measures only Qwen3 models that are already installed:
- first and repeated short response (the first run is not assumed to be cold because the model may already be loaded);
- reasoning, coding, Russian-language, instruction-following, and conversation-memory cases;
- a weighted quality rubric (25/20/15/15/15/10) saved with the JSON report; quality scores are intentionally left for review rather than fabricated by a timer.
- wall time, model load time, token throughput, RAM snapshots, and Ollama process CPU time;
- model metadata and Ollama version;
- visible `OLLAMA_*` environment values and `ollama ps` runtime status, when the CLI is available.

The script does not download or remove models, start Ollama, modify Windows environment variables, or change persistent Ollama settings. It writes JSON and CSV reports to the desktop. Timing and resource metrics are calculated automatically; answer quality must be reviewed against the included rubric. It requests a 10-minute model keep-alive during the test.

## Current limitations / work still requiring local validation

- Model switching between Qwen3 1.7B, 4B, and 8B is not automatic. The benchmark first needs real measurements from the user's machine.
- Actual RAM/CPU/GPU behavior and Ollama version cannot be confirmed by GitHub CI.
- The benchmark tests only models already present in the local Ollama installation; it never downloads candidates.
- GPU acceleration is not forced or assumed.
- No ASTER build is installed by this branch.

## How to run the local benchmark later

1. Download `windows-wpf/scripts/Measure-OllamaPerformance.ps1` from this branch.
2. Keep Ollama running normally. Do not start a second server.
3. Run the script in PowerShell. It tests only installed Qwen3 models.
4. Send the generated JSON and CSV reports back for analysis.

Default context is 4096 tokens. The script runs seven cases per installed candidate model and can take several minutes, especially on CPU.
