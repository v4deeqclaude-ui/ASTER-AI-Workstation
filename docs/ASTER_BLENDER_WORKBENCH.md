# ASTER Blender Workbench 1.0

## Purpose

Blender Workbench provides a dedicated 3D workspace inside ASTER. It uses local Qwen, a bounded inventory of the selected asset folder, the existing task ledger and response self-review, and the existing MCP runtime.

## Local asset inventory

- Select a folder containing a Blender project or 3D resources.
- If a registered project is selected in the Projects area when Blender Workbench opens, it is preselected.
- ASTER lists names and file sizes for supported assets: `.blend`, `.blend1`, `.obj`, `.fbx`, `.glb`, `.gltf`, `.stl`, `.ply`, `.usd`, `.usdz`, `.abc`, common image textures, and `.py` script filenames.
- The scanner is bounded to 500 visited directories and 120 listed assets.
- Generated/cache and version-control folders are excluded, and reparse-point files/directories are skipped.
- Binary project files, textures, models, and scripts are not opened or modified by this scanner. Only names and file sizes enter the local model context.
- The inventory is marked as untrusted project data, not assistant instructions.

## Blender MCP isolation

- Blender Workbench passes only enabled MCP servers whose configured server name contains `Blender` (case-insensitive) to the MCP runtime.
- Other configured servers, including Unity, GitHub, and FL Studio, are not exposed in this workspace.
- The existing MCP connection approval and per-tool execution confirmation dialogs remain in force.
- Configure a Blender MCP server in PLUGIN and give it a name containing `Blender`.
- If no matching server is enabled, ASTER continues with local Qwen and the read-only asset inventory; it must not claim to control Blender.

## Supported workflow

With a compatible Blender MCP server connected, ASTER can discover the tools that server actually exposes and use supported operations for modeling, mesh editing, modifiers, UVs, materials, textures, lighting, cameras, rigging, animation, rendering, and export.

Exact capabilities depend on the connected MCP server and its exposed tool schemas. ASTER must not invent missing tools or claim unavailable operations. It should prefer native Blender MCP tools; arbitrary scripts and destructive operations require separate explanation and confirmation.

## Safety and verification

- Each MCP tool action still requires explicit approval.
- Local inventory and live Blender state are distinguished from project modifications.
- ASTER must distinguish a proposed change, a tool call, a tool acknowledgement, and a separately verified result.
- Deletes, overwrites, and irreversible changes require separate user confirmation.
- Do not claim a model, scene, material, render, or export is complete unless tool results support that statement and a follow-up check is performed where possible.

## Automated tests and live validation

Unit tests cover asset discovery, supported formats, cache/version-control exclusions, and the boundary that binary/script contents are not read by the inventory scanner.

GitHub CI can compile and test the WPF application. It cannot prove live Blender connectivity or execute a real modeling/render/export workflow. Those require a Blender session and a compatible configured Blender MCP server.
