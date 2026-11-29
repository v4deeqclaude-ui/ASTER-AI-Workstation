# ASTER Response Self-Review Loop 1.1

## Purpose

The local response guard checks selected consistency and evidence claims before an answer is displayed. When it finds an issue, it can request one bounded correction pass from the same local Ollama model.

## Flow

1. ASTER produces its normal answer using the configured local Ollama model.
2. The deterministic guard checks for empty output, selected completion/availability contradictions, and unsupported certainty wording.
3. Russian `ё/е` variants are normalized so negated verification wording is not mistaken for positive evidence.
4. If no findings exist, the original answer is shown without an extra model call.
5. If findings exist, ASTER sends the prior conversation, the original answer, and a concise correction request to the same local model.
6. A candidate answer is accepted only when it is non-empty and all deterministic findings are cleared.
7. If correction fails or any finding remains, the original answer is retained and unresolved findings are logged.

## Safety boundaries

- Exactly one correction attempt is made; there is no recursive review loop.
- The correction prompt explicitly forbids adding facts, inventing tool results, or dropping user constraints.
- The self-review is not treated as proof that an external action succeeded.
- Tool and application approval checks remain unchanged.
- The correction call uses the existing local Ollama endpoint and model; no cloud service or additional model is introduced.
- The correction is attempted only when the guard detects a finding, limiting additional compute on modest hardware.

## Validation

Deterministic tests cover empty answers, contradictory completion claims, unsupported certainty, positive and negated verification language, correction acceptance, safety constraints, and the no-extra-model-call path for already-clean answers. CI validates the full application build and the intelligence/security suites.
