# ASTER — архитектура текущей WPF-линии

**Снимок:** 2026-11-30  
**Исходник:** удалённая ветка `fix/aster-ollama-benchmark-unload-1.0`.  
**Важно:** это описание обнаруженной реализации, а не обещание будущих функций.

## 1. Решение и границы

Текущая реализация — WPF desktop application на .NET 10 / C#. Solution: `windows-wpf/ASTER.Workstation.sln`.

Проекты:
- **ASTER.Workstation.App** — WPF UI, приложение и значительная часть AI/application services. Target: `net10.0-windows`, WPF включён.
- **ASTER.Workstation.Core** — общие модели, контракты и пути. Target: `net10.0`.
- **ASTER.Workstation.Data** — SQLite persistence/repositories; зависит от Core.
- **ASTER.Workstation.Projects** — файловое сканирование и контекст проектов; зависит от Core.

App ссылается на Core, Data и Projects. Это фактическая структура solution; не следует путать её с целевой модульной архитектурой.

## 2. AI transport и модели

В исследованной ветке фактический основной локальный transport — Ollama HTTP API:
- `GET /api/tags` — список моделей;
- `GET /api/ps` — загруженные модели;
- `POST /api/chat` — диалог;
- `POST /api/show` — сведения о модели;
- `POST /api/generate` с `keep_alive=0` — unload-процедура.

Существуют intent analysis, reasoning, inference routing, model selection, resource intelligence и lifecycle services. Это уже больше простого чата, но не завершённый универсальный provider-neutral Model Hub. Подключение облачных провайдеров не считать реализованным без соответствующих адаптеров и тестов.

## 3. Хранение и контекст

Data project использует SQLite. Обнаружены memory services/curator и task execution ledger, сохраняющий задачи, шаги, действия и результаты проверки. Projects project отвечает за обзор каталогов и проектный контекст.

Наличие сервисов не доказывает полную проверку миграций, аварийного восстановления и изоляции нескольких пользовательских проектов.

## 4. Планирование и инструменты

Обнаружены task planner, dependency planner/store, skill runtime, tool relevance, MCP runtime, Streamable HTTP client, server selection и secret store. Есть GitHub workspace, Unity/Blender workspaces и FL Studio connector.

Фактическое подключение пользовательских серверов и внешних редакторов требует отдельных интеграционных проверок. Все side effects должны проходить через ограниченную систему разрешений; полноту этого enforcement необходимо проверять отдельно.

## 5. Сборка и проверка

Workflow `.github/workflows/build-wpf.yml` выполняет:
1. PowerShell AST syntax validation.
2. .NET restore.
3. ASTER Connect security tests.
4. ASTER intelligence tests.
5. Windows x64 publish.
6. ASTER Connect bundling и artifact upload.

Успешный CI подтверждает только шаги этого workflow. Он не подтверждает ручную работу на ноутбуке, Ollama inference, Unity Editor или Blender.

## 6. Известные архитектурные ограничения

- Существенная часть сервисов сосредоточена в App project.
- AI provider abstraction пока ориентирована на Ollama.
- Model routing частично детерминирован по intent/маркерам и ресурсным порогам; нужна валидация на воспроизводимых benchmark-наборах.
- Полноценные Image Studio, Video Studio и Audio Studio в исследованной ветке не обнаружены.
- Root README и default branch отстают от активной WPF feature-линии.

## 7. Целевое направление без преждевременного переписывания

Следующие архитектурные изменения выполнять постепенно:
1. Описать provider-neutral model request/response, capability, cancellation, timeout и error contracts.
2. Выделить provider adapters, сохранив текущий Ollama adapter.
3. Уточнить permission broker для MCP/skills/Code Engine.
4. Проверить атомарность task persistence и recovery.
5. Подключать Studio-модули через стабильные контракты, не напрямую к UI.

Не переносить классы между проектами массово до карты runtime dependencies и тестов контрактов.
