# ASTER Response Self-Review Loop 1.0

## Purpose

This stage closes the gap between diagnostic response checks and the requested correction behavior. The local response guard can now request one correction pass before the answer is displayed.

## Flow

1. ASTER produces its normal answer using the configured local Ollama model.
2. The deterministic quality guard checks for empty output, selected contradictions, and unsupported certainty wording.
3. If no findings exist, the original answer is shown without an extra model call.
4. If findings exist, ASTER sends the prior conversation, the original answer, and a concise correction request to the same local model.
5. The candidate answer is accepted only when it is non-empty and has fewer deterministic findings than the original.
6. If correction fails or does not improve the finding count, the original answer is retained and the unresolved finding is logged.

## Safety boundaries

- Exactly one correction attempt is made; there is no recursive review loop.
- The correction prompt explicitly forbids adding facts, inventing tool results, or dropping user constraints.
- The self-review is not treated as proof that an external action succeeded.
- Tool and application approval checks remain unchanged.
- The correction call uses the existing local Ollama endpoint and model; no cloud service or additional model is introduced.
- The correction is attempted only when the guard detects a finding, limiting additional compute on the user's i5 / 16 GB system.

## Validation

Unit tests cover improvement selection and the correction prompt's evidence and constraint safeguards. CI validates the full application build and existing intelligence/security suites.
