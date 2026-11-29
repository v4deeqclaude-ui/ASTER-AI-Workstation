# ASTER Adaptive Intelligence 1.0

## Purpose

Adaptive Intelligence 1.0 lets ASTER remember durable user preferences and corrections without training or modifying the language model. Learning is retrieval-based and stored locally in the existing SQLite memory database.

## What is learned

The deterministic learner accepts only messages containing an explicit durable signal, such as:

- "в дальнейшем" / "впредь"
- "всегда" / "никогда"
- "каждый раз"
- "больше не"
- "запомни"
- "я предпочитаю"
- "мне удобнее" / "мне важно"
- "мне нравится" / "мне не нравится"
- "я не люблю"

Ordinary one-time requests are not treated as durable preferences.

For "каждый раз" statements, only the sentence containing that phrase is stored as the rule. The original user message is retained as source evidence.

## Privacy and evidence

- Rules are stored in the local `AsterMemories` SQLite table under the category `Адаптивные правила`.
- The source excerpt is retained for traceability.
- Messages containing credential, payment, medical, intimate, political, or other configured sensitive markers are rejected by the deterministic learner.
- Questions, short messages, vague instructions, and one-off requests are rejected.
- No cloud service or model fine-tuning is used.
- Optional local Ollama embeddings are used only when available; lexical/context fallback remains functional.

## Applying learned rules

Up to five active adaptive rules are added to the system prompt separately from ordinary reference memories. ASTER is instructed to apply only relevant rules.

A direct instruction in the current user message always takes precedence over an older learned rule. A learned rule is context, not permission to perform an external action.

The existing Memory window can display and delete adaptive rules because they use the existing memory store and UI.

## Failure behavior

Adaptive learning runs after the assistant response. Its failures are logged locally and do not prevent the normal chat response from being saved or displayed.

## Validation

Unit tests cover explicit durable corrections, preferences, repeated-behavior wording, rejection of one-off requests, privacy filtering, vague rules, and prompt precedence.
