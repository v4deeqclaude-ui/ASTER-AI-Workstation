# ASTER — текущее состояние разработки

**Дата снимка:** 2026-12-01  
**Репозиторий:** https://github.com/v4deeqclaude-ui/ASTER-AI-Workstation  
**Актуальная рабочая линия:** WPF / .NET 10 / C#  
**Текущая ветка:** `feature/aster-evolution-7-baseline-1.0`  
**Базовая точка новой ветки:** `f8985a626b8bcdd410dd742a9bca3d87fd2debcb`

> Это состояние удалённого GitHub-репозитория. Локальная рабочая копия пользователя была удалена ранее; её новое расположение не подтверждено. Локальный git status, сборка на компьютере пользователя и установленное приложение не проверялись.

## Git и контрольные точки

- Default branch: `main`; не использовать как активную WPF-линию без отдельной интеграционной проверки.
- Предыдущая рабочая ветка: `fix/aster-ollama-benchmark-unload-1.0`.
- Последний известный кодовый commit: `ae1739bfe2c7a15f609a86a0d2121f6990720f93`.
- CI для последнего известного кодового commit: run `46508017116`, SUCCESS.
- Последний известный commit предыдущей fix-ветки: `f8985a626b8bcdd410dd742a9bca3d87fd2debcb`; CI run `46508698555`, SUCCESS.
- Создана новая изолированная ветка `feature/aster-evolution-7-baseline-1.0` от `f8985a626b8bcdd410dd742a9bca3d87fd2debcb`.
- В ней создан документационный commit `292ca50a8fddeaa1fc1190cbd5b9fbd2bf9c5351`: root README теперь различает WPF-линейку и ранний Electron-прототип.
- README-only commit не запускал WPF workflow, поскольку root README не входит в его path filters. Для последующих обновлений файлов в `docs/**` workflow должен запускаться.
- Не выполнять merge в `main`; не считать локальную копию пользователя синхронизированной.

## Сводка компонентов

| Область | Статус | Доказательство / ограничение |
|---|---|---|
| WPF приложение .NET 10 | IMPLEMENTED | Solution и App/Core/Data/Projects присутствуют |
| Windows x64 build | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| Intelligence tests | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| ASTER Connect security tests | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| Ollama chat | IMPLEMENTED | Код присутствует; локальное соединение сейчас не проверено |
| Model selection / inference routing | IMPLEMENTED | Существующая маршрутизация; не полноценный provider-neutral Model Hub |
| Serial local model resource slot | IMPLEMENTED | Общая последовательная очередь присутствует |
| Task planner / execution ledger | IMPLEMENTED | Сервисы и SQLite-состояния присутствуют |
| MCP runtime | IMPLEMENTED | Код присутствует; подключение пользовательских MCP-серверов не подтверждено |
| Unity / Blender workspaces | IMPLEMENTED | Контекстные сервисы присутствуют; реальные редакторы отдельно не проверены |
| FL Studio connector | IMPLEMENTED | Код присутствует; реальный пользовательский сценарий не проверен |
| Image Studio | NOT_STARTED | Полноценный самостоятельный модуль не подтверждён |
| Video Studio | NOT_STARTED | Полноценный самостоятельный модуль не подтверждён |
| Audio Studio | NOT_STARTED | Полноценный самостоятельный модуль не подтверждён |
| Benchmark unload safety | TESTING | Код прошёл CI; локальный Ollama runtime-тест не выполнен |
| Local model benchmark | IN_PROGRESS | Исторические ручные результаты есть; новый безопасный сценарий ещё не запущен пользователем |

## Последний завершённый этап

**Аудит удалённой WPF-линии, hardening Ollama benchmark safety и документирование точки восстановления.**

Подтверждено последним известным полным CI для code commit `ae1739b`:
- PowerShell syntax validation;
- .NET restore;
- ASTER Connect security tests;
- ASTER intelligence tests;
- Windows x64 publish;
- bundling и upload artifacts.

Дополнительно создана ветка ASTER Evolution 7 baseline и уточнён root README, чтобы он не выдавал Electron-прототип за актуальную WPF-точку входа.

## Текущая задача

**Фаза:** стабилизация и восстановление рабочей среды.  
**Статус:** IN_PROGRESS.

1. Восстановить локальную рабочую копию из актуальной WPF-ветки.
2. Проверить локальный `git status --short --branch`, не перезаписывая пользовательские файлы.
3. Сверить локальный HEAD с удалённой веткой.
4. Проверить .NET SDK и доступность Ollama.
5. Перед benchmark проверить `ollama ps`; не трогать уже загруженные пользователем модели.
6. Запустить ограниченный runtime-тест benchmark safety.
7. Проверить unload, отчёты JSON/CSV и сценарии безопасной остановки.
8. Только после успешной ручной проверки повысить runtime safety до VERIFIED.

## Аппаратная база — историческая

Последняя предоставленная диагностика: Windows 11, Intel Core i5-1240P, 16 GB RAM, Intel Iris Xe, Ollama 0.40.19. Свободная RAM тогда составляла около 5.96 GB. Это исторический снимок, не live-диагностика. Не запускать тяжёлые модели без новой проверки свободной памяти.

## Ограничения доказательств

- GitHub API не предоставляет локальный `git status` пользователя.
- Успешный CI не доказывает, что Ollama unload работает на ноутбуке.
- Реальная работа Unity, Blender, MCP и FL Studio не подтверждена текущей сессией.
- README documentation update не является проверкой runtime приложения.
- Не считать функции RELEASE_READY без соответствующих интеграционных и ручных тестов.

## Следующий конкретный шаг

Восстановить локальную рабочую копию в отдельной новой папке из ветки `feature/aster-evolution-7-baseline-1.0`, не затрагивая старые каталоги и пользовательские данные. После этого выполнить read-only проверку Git и среды. Только затем запускать benchmark.

## Статусы разработки

- `NOT_STARTED`
- `IN_PROGRESS`
- `BLOCKED`
- `IMPLEMENTED`
- `TESTING`
- `VERIFIED`
- `COMPLETED`
- `DEFERRED`

`COMPLETED` присваивать этапу только после необходимых проверок, обновления документации и отдельного commit.
