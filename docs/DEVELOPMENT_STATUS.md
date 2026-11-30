# ASTER — текущее состояние разработки

**Дата снимка:** 2026-11-30  
**Репозиторий:** https://github.com/v4deeqclaude-ui/ASTER-AI-Workstation  
**Платформа:** Windows 11, WPF, .NET 10, C#  
**Рабочая ветка:** `fix/aster-ollama-benchmark-unload-1.0`  
**Исходная feature-ветка:** `feature/aster-local-model-validation-1.0`

> Это состояние удалённого GitHub-репозитория. Локальный `git status`, файлы пользователя и установленное приложение не проверялись.

## Git и контрольные точки

- Default branch: `main` (не использовать как текущую рабочую ветку без отдельной интеграционной процедуры).
- Последний стабильный базовый commit исходной линии: `ce1da9d8874a3f07eec445696403dd04c2ee715f`; CI run `46491576604` успешен.
- Последний полностью CI-проверенный benchmark safety commit: `d56621210b57e9e073e88c585ecb97bafdb29281`; run `46507334222` успешен.
- Последний кодовый commit: `ae1739bfe2c7a15f609a86a0d2121f6990720f93`.
- Документация синхронизирована после успешного CI; точный актуальный HEAD всегда проверяется по Git ref, а не фиксируется самоссылкой в этом файле.
- Для последнего кодового commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93` полный CI run `46508017116` завершился успешно. После него создан documentation-only commit `feb6a33e31a82426bd87298ccb95ea2e3dd20639`; исходный код не менялся.
- Состояние локальной рабочей копии пользователя: UNKNOWN / NOT_INSPECTED.

## Сводка компонентов

| Область | Статус | Доказательство / ограничение |
|---|---|---|
| WPF приложение .NET 10 | IMPLEMENTED | Проекты App/Core/Data/Projects присутствуют |
| Windows x64 build | VERIFIED | Успешная публикация в CI на базовом и benchmark safety commits |
| Intelligence tests | VERIFIED | Прошли в CI run `46507334222` |
| ASTER Connect security tests | VERIFIED | Прошли в CI run `46507334222` |
| Ollama chat | IMPLEMENTED | Код присутствует; локальное соединение на ноутбуке не проверено сейчас |
| Model selection / inference routing | IMPLEMENTED | Существующая детерминированная логика; не полноценный provider-neutral Model Hub |
| Serial local model resource slot | IMPLEMENTED | Реализована общая последовательная очередь |
| Task planner / execution ledger | IMPLEMENTED | Сервисы и SQLite-состояния присутствуют |
| MCP runtime | IMPLEMENTED | Наличие кода подтверждено; подключение пользовательских MCP-серверов не подтверждено |
| Unity / Blender workspaces | IMPLEMENTED | Контекстные сервисы есть; реальные редакторы отдельно не проверены |
| FL Studio connector | IMPLEMENTED | Код есть; реальный пользовательский сценарий не проверен |
| Image Studio | NOT_STARTED | Полноценный самостоятельный модуль не обнаружен |
| Video Studio | NOT_STARTED | Полноценный самостоятельный модуль не обнаружен |
| Audio Studio | NOT_STARTED | Полноценный самостоятельный модуль не обнаружен |
| Benchmark unload safety | TESTING | Кодовые изменения прошли CI; локальный runtime-тест ещё не выполнен |
| Локальный benchmark моделей | IN_PROGRESS | Есть исторические ручные результаты; новый безопасный скрипт ещё не запущен пользователем |

## Последний завершённый этап

**Первичный аудит и реализация безопасной выгрузки Ollama-моделей в benchmark-скрипте.**

Подтверждено в CI для commit `d56621210b57e9e073e88c585ecb97bafdb29281`:
- PowerShell syntax validation;
- .NET restore;
- ASTER Connect security tests;
- ASTER intelligence tests;
- Windows x64 publish;
- bundling и загрузка артефактов.

Последующее изменение `ae1739bfe2c7a15f609a86a0d2121f6990720f93` обрабатывает отказ `/api/ps` и удаляет `OLLAMA_HOST` из открытого allowlist. Его CI run `46508017116` завершился успешно.

## Текущая задача и изменённые файлы

- `windows-wpf/scripts/Measure-OllamaPerformance.ps1`: проверка исходно загруженных моделей, безопасный unload и polling `/api/ps`, остановка при внешней активности, обработка ошибок runtime inspection, redaction переменных окружения.
- `windows-wpf/docs/ASTER_LOCAL_MODEL_INSTALLATION_AND_VALIDATION_1_0.md`: описание безопасной процедуры benchmark.
- `.github/workflows/build-wpf.yml`: включение fix-ветки в CI.
- `docs/*`: аудит, статус, журнал, roadmap, безопасность, восстановление и benchmark-документация.

## Последняя известная аппаратная база

По ранее предоставленной пользователем диагностике: Windows 11, Intel Core i5-1240P, 16 GB RAM, Intel Iris Xe, Ollama 0.40.19. Это исторический снимок, не live-диагностика.

## Ограничения доказательств

- GitHub API не предоставляет локальный `git status` пользователя.
- Успешный CI не доказывает, что локальный Ollama запустится или что unload корректно работает на ноутбуке.
- Реальная работа Unity, Blender, MCP и FL Studio на пользовательском оборудовании не подтверждена текущей сессией.
- Результаты CI не смешивать с качественными benchmark-результатами моделей.

## Следующие действия

1. CI run `46508017116` для кодового commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93` успешно завершён.
2. Следующий этап — безопасно подготовить локальную копию после проверки `git status --short --branch`; не перезаписывать пользовательские изменения.
3. Перед запуском benchmark убедиться, что `ollama ps` пуст.
4. Запустить скрипт с ограниченным набором уже установленных моделей.
5. Проверить, что каждая тестовая модель исчезает из `ollama ps`, а отчёты JSON/CSV создаются.
6. Только после этого присвоить runtime safety статус VERIFIED и переходить к следующему инженерному этапу.
