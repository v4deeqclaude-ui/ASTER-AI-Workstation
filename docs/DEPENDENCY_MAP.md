# ASTER — карта зависимостей

Карта составлена по текущему удалённому дереву WPF-ветки. Это карта обнаруженных зависимостей, а не окончательная схема всех runtime-вызовов.

## Верхний уровень

- WPF UI / Chat / Settings
  - использует application services из `ASTER.Workstation.App`.
- `ASTER.Workstation.App`
  - ссылается на `ASTER.Workstation.Core`;
  - ссылается на `ASTER.Workstation.Data`;
  - ссылается на `ASTER.Workstation.Projects`.
- `ASTER.Workstation.Data`
  - SQLite database;
  - project repository.
- `ASTER.Workstation.Core`
  - общие модели, интерфейсы и пути.
- `ASTER.Workstation.Projects`
  - сканирование файлов и контекст каталогов проектов.

## AI / локальные модели

- Chat UI → `OllamaChatClient` → Ollama HTTP API.
- Chat UI → `AsterIntentAnalyzer` → `AsterInferenceRouter`.
- Model selection → `AsterModelSelectionService` → каталог установленных моделей Ollama.
- Model requests → `AsterResourceIntelligenceService` → единый SemaphoreSlim slot.
- Model requests → `AsterModelLifecycleService` → `/api/tags`, `/api/ps`, unload API.
- Performance logging → `AsterPerformanceManager` → `WorkspaceActivityLog`.
- Memory → `AsterMemoryService` / `AsterMemoryCurator` → локальное хранилище и embedding client.

## Задачи и инструменты

- Task planner → dependency planner/store → task execution service.
- Task execution service → SQLite database; хранит шаги, действия, статусы и результаты проверки.
- Skill runtime / tool relevance → выбор доступных инструментов.
- MCP runtime → MCP server selection, transport client и secret store.
- GitHub workspace → GitHub OAuth clients и repository operations.

## Специализированные рабочие области

- Unity workspace → Unity project context service → файловая структура Unity-проекта.
- Blender workspace → Blender project context service → файловая структура Blender-проекта.
- FL Studio workspace → FL Studio connector service → внешнее приложение/интерфейс интеграции.
- Music workspace → локальные музыкальные операции и коннектор.

## Сборка и проверка

- GitHub Actions → .NET 10 setup → restore solution → security tests → intelligence tests → publish Windows x64 → bundle ASTER Connect → artifacts.
- PowerShell scripts → Ollama HTTP API / Ollama CLI; выполняются отдельно от WPF runtime.

## Архитектурные границы для следующего этапа

1. Не переносить сервисы массово без тестов.
2. Зафиксировать публичные контракты между App, Core, Data и provider adapters.
3. Отделить provider-neutral Model Hub от Ollama-specific implementation.
4. Не давать MCP/skills прямой доступ к произвольной файловой системе.
5. Все изменения задач и внешние side effects должны проходить через единый permission/verification layer.
6. Image/Video/Audio Studio должны подключаться через контракты, а не прямые зависимости от UI.
