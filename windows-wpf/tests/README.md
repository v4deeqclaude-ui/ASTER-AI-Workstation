# Automated tests

The repository contains automated .NET test projects. Run them from the repository root with .NET 10 SDK installed.

## Intelligence and application tests

```powershell
dotnet test windows-wpf/tests/ASTER.Workstation.Intelligence.Tests/ASTER.Workstation.Intelligence.Tests.csproj --configuration Release
```

These tests cover conversation context, intent and reasoning, memory and adaptive learning, task planning and recovery, tool relevance, skills, creative workspaces, performance routing, resource budgets, response quality checks, and Unity/Blender project-context safeguards.

## ASTER Connect security tests

```powershell
dotnet test services/ASTER.Connect.Tests/ASTER.Connect.Tests.csproj --configuration Release
```

## CI validation

GitHub Actions additionally restores dependencies, publishes the Windows x64 WPF application, publishes ASTER Connect as a self-contained Windows x64 component, and verifies connector bundling. CI artifact uploads do not mean the app was installed or tested against the user's local Ollama instance or desktop applications.

## Manual checks still required on the user's PC

- Confirm the configured Ollama endpoint and Qwen model respond on the target machine.
- Observe real response latency and memory use while using ASTER.
- Connect and verify the relevant MCP providers with the actual Unity/Blender editors.
- Verify FL Studio MIDI Bridge behavior in the user's running FL Studio project.

No local user data is required to run the automated test suites; the database migration tests use temporary SQLite files.
