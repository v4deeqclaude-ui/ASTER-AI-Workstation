# ASTER — текущее состояние разработки

**Дата снимка:** 2026-12-01  
**Репозиторий:** https://github.com/v4deeqclaude-ui/ASTER-AI-Workstation  
**Актуальная рабочая линия:** WPF / .NET 10 / C#  
**Текущая ветка:** `feature/aster-evolution-8.0`  
**Базовая точка Evolution 8.0:** `4050318365a5641fa7c3b2b13a586d6c65c6f6ce`  
**Последний кодовый коммит:** `5b4e1550c7d2179276a778a78ab53c0b147fac13`  
**Последний документационный коммит:** `9de2df7a78c9367648b7d3b20098213b66f8a845`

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
- Актуальное сравнение `feature/aster-evolution-7-baseline-1.0...feature/aster-evolution-8.0`: 17 commits ahead, 0 behind. В Evolution 8.0 уже присутствовали audit и отдельные model-routing изменения до текущей серии работ.
- В текущей сессии добавлены изменения в тесты, маршрутизацию вложенных исходников и безопасные настройки model unload; см. `DEVELOPMENT_LOG.md`.
- Не выполнять merge в `main`; не считать локальную копию пользователя синхронизированной.

## Сводка компонентов

| Область | Статус | Доказательство / ограничение |
|---|---|---|
| WPF приложение .NET 10 | IMPLEMENTED | Solution и App/Core/Data/Projects присутствуют |
| Windows x64 build | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| Intelligence tests | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| ASTER Connect security tests | VERIFIED | Последний известный полный CI run `46508017116` успешен |
| Ollama chat | IMPLEMENTED | Код присутствует; локальное соединение сейчас не проверено |
| Model selection / inference routing | TESTING | Есть Fast/Deep/Coding и RAM guardrails; расширено покрытие Coding и учёт содержимого вложений; provider-neutral Model Hub ещё не реализован |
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

**Фаза:** Phase 1 — надёжность маршрутизации локальных моделей.  
**Статус:** TESTING.

1. Добавлено покрытие Coding-role выбора модели: наличие модели, отсутствие модели и ограничение по свободной RAM.
2. Исправлен вызов маршрутизатора: анализ модели и сложности теперь учитывает полный `promptText`, включая содержимое прикреплённых текстовых/исходных файлов, а не только короткий текст пользователя.
3. Добавлены тесты распознавания исходного кода в контексте вложения и отрицательный тест для обычного сообщения.
4. Для новых конфигураций включена безопасная выгрузка предыдущей модели, успешно использованной самим ASTER; явно сохранённое пользователем значение `false` не перезаписывается. Модели, загруженные другими приложениями, сервис не выгружает.
5. Добавлены тесты default settings для model routing/unload.
6. Изменения находятся в коммитах `4056935beeb3330c4490219590bb813849b7c429`, `fd5e28d81acf5750468d5479491dcc5c85a65632`, `4a741cd1278b987017f7ce3e1ed594dc68b66c29`, `f68b79994c673379b36528ee85a43dc60d17aa6c`, `53e701afa5c4abb9489e271c4307e983fffada6c` и `5b4e1550c7d2179276a778a78ab53c0b147fac13`.
7. CI для новых коммитов ещё не подтверждён доступными статусами; не объявлять тесты пройденными до результата workflow.
8. Локальный runtime-тест ASTER/Ollama на компьютере пользователя остаётся отдельным обязательным gate.

## Аппаратная база — историческая

Последняя предоставленная диагностика: Windows 11, Intel Core i5-1240P, 16 GB RAM, Intel Iris Xe, Ollama 0.40.19. Свободная RAM тогда составляла около 5.96 GB. Это исторический снимок, не live-диагностика. Не запускать тяжёлые модели без новой проверки свободной памяти.

## Ограничения доказательств

- GitHub API не предоставляет локальный `git status` пользователя.
- Успешный CI не доказывает, что Ollama unload работает на ноутбуке.
- Реальная работа Unity, Blender, MCP и FL Studio не подтверждена текущей сессией.
- README documentation update не является проверкой runtime приложения.
- Не считать функции RELEASE_READY без соответствующих интеграционных и ручных тестов.

## Следующий конкретный шаг

1. Подтвердить CI для текущей серии коммитов Evolution 8.0.
2. После сборки восстановить локальную копию из `feature/aster-evolution-8.0` в отдельную новую папку, не затрагивая пользовательские каталоги.
3. Выполнить read-only проверку Git/SDK/Ollama и проверить текущий `ollama ps`.
4. Провести ограниченный runtime-тест ASTER с локальной моделью, не выгружая модели, загруженные пользователем вне ASTER.
5. После этого продолжить provider-neutral Model Hub contracts.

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


### Safety gate correction — model unload

Automatic model unloading remains **opt-in**. ASTER's in-process model history cannot prove that a different application is not using a model. Do not enable it by default until cross-client usage can be detected or coordinated. Existing user preferences are preserved.


### CI feedback — coding detector

The first full intelligence test run identified a source-code marker gap (English C# `class` declaration). The marker set has been expanded; the next CI run must confirm the fix. Do not mark the coding route VERIFIED until the updated suite passes.


### UI validation correction

A CI compile error identified that the Coding model field was nested inside the automatic-unload CheckBox. The XAML has been corrected; do not mark the settings UI complete until CI passes.
