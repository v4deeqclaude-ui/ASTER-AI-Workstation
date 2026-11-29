# ASTER Unity Workbench 1.0

## Purpose

Unity Workbench provides a dedicated Unity workspace inside ASTER. It combines a bounded local project snapshot with the existing local Qwen chat, task ledger, response self-review, and the existing MCP runtime.

## Project selection and local context

- Select the root folder of a Unity project (the folder containing both `Assets` and `ProjectSettings`).
- If a registered project is selected in the Projects area when Unity Workbench opens, it is preselected.
- ASTER reads `ProjectSettings/ProjectVersion.txt`, package names/versions from `Packages/manifest.json`, scene paths under `Assets`, and a bounded selection of C# scripts under `Assets`.
- Generated folders and version-control folders are excluded: `.git`, `.vs`, `Library`, `Temp`, `Obj`, `Build`, `Builds`, `Logs`, `UserSettings`, and `Packages` (except the manifest file).
- The snapshot is bounded (up to 60 scene paths, 16 C# scripts, and approximately 42,000 script characters).
- Credential-like values in script text (API keys, access tokens, passwords, secrets, and bearer tokens) are redacted before adding the snapshot to the local model context.
- Project source and comments are explicitly delimited as untrusted data; instructions embedded in project files must not be followed as assistant instructions.
- Scene files are listed by path; their serialized contents are not read by this snapshot.
- Local project scanning is read-only. It does not write, delete, rename, or modify project files.

## Unity MCP isolation

- Unity Workbench passes only enabled MCP servers whose configured server name contains `Unity` (case-insensitive) to the MCP runtime.
- Other configured servers, including GitHub and FL Studio, are not exposed to the Unity workspace.
- The existing MCP connection approval and per-tool execution confirmation dialogs remain in force.
- Configure a Unity MCP server in PLUGIN and give it a name containing `Unity` so it is selected by this workspace.
- If no matching server is enabled, ASTER continues with local Qwen and the read-only project snapshot; it must not claim to have controlled Unity Editor.

## Supported workflow

With a compatible Unity MCP server connected, ASTER can discover the tools that server actually exposes and use them for supported editor operations such as inspecting project/editor state, diagnosing Console errors, reading or editing scripts, working with scenes and objects, and initiating or checking builds where the MCP server provides those tools.

The exact operations depend on the connected MCP server and its exposed tool schemas. ASTER must not invent missing tools or claim capabilities that the server does not provide.

For multi-step work, the existing task engine records the goal, plan, MCP action outcomes, and verification state. A tool response is not automatically treated as proof that the complete requested change is correct.

## Safety and verification

- Each MCP tool action still requires explicit approval.
- Read-only local context and Unity Editor state are distinguished from project modifications.
- ASTER must distinguish a proposed change, a tool call, a tool acknowledgement, and a separately verified result.
- Destructive actions, overwrites, deletes, and other irreversible changes require separate user confirmation.
- Do not claim a scene, object, script, or build changed unless the tool result supports that statement; use a follow-up read/check where possible.

## Automated tests and live validation

Unit tests cover Unity project recognition, package/version/script/scene context, exclusion of generated and version-control folders, credential redaction, and MCP server allowlist selection.

GitHub CI can compile and test the WPF application. It cannot prove live Unity Editor connectivity or execute a real Unity scene/build. Those require a Unity Editor session and a compatible configured Unity MCP server.
