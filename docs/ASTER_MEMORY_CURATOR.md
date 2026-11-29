# ASTER Memory Curator

ASTER can use its configured local Ollama chat model to identify durable facts in user messages after the normal assistant reply has been shown.

## How it works

- Runs only for user messages between 24 and 6,000 characters.
- Uses the existing local Ollama endpoint and chat model; no cloud service is contacted.
- Asks for at most three durable facts in a strict JSON shape.
- Each candidate must include an exact evidence excerpt found in the original user message. Candidates without matching evidence are rejected.
- Rejects obvious credentials and sensitive-data markers, unsupported categories, low-confidence results, malformed JSON and unverified replacement IDs.
- The extraction request has a 20-second timeout. If Ollama is unavailable, slow, or returns invalid data, the normal chat answer and existing phrase-based memory continue to work.
- Semantic embeddings are optional. If the embedding model is unavailable, curated facts are stored and searched lexically.

## Duplicate and changing facts

- Repeated normalized facts update the existing record rather than creating another row.
- When the local model identifies an explicit correction, it may refer to an existing active memory by ID. The ID is accepted only when it exists, is active and has the same category.
- The old row is marked `superseded`, not deleted. The new active row stores the ID it supersedes.
- The original evidence excerpt is retained in SQLite for traceability.
- Search and prompt context use active memories only. Superseded entries remain in the local database and are labelled as outdated in the memory list.

## Local storage and migration

The existing SQLite database is extended additively with `SourceExcerpt`, `Status` and `SupersedesId`. Existing memories are preserved and default to active. No cloud storage or remote AI routing is introduced.
