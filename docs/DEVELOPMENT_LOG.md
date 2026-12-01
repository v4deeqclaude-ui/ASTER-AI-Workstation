# ASTER — журнал разработки

## 2026-11-30 — восстановление состояния и аудит ветки

- Проверен доступный удалённый репозиторий ASTER.
- Подтверждено, что default branch — `main`, но актуальная работа по локальным моделям находится в `feature/aster-local-model-validation-1.0`.
- Последний commit исходной ветки: `ce1da9d8874a3f07eec445696403dd04c2ee715f`.
- Последняя CI-сборка этого commit успешна: GitHub Actions run `46491576604`.
- Проверены WPF solution, структура App/Core/Data/Projects, тестовый проект, workflow и документы локальных моделей.
- Обнаружено отсутствие центральных документов `DEVELOPMENT_STATUS.md`, `DEVELOPMENT_LOG.md`, `ARCHITECTURE_AUDIT.md`, `DEPENDENCY_MAP.md`, `ROADMAP.md`, `TEST_STRATEGY.md`, `SECURITY.md`, `RECOVERY.md`.
- Зафиксировано расхождение: root README и default branch описывают ранний Electron/WPF этап, тогда как текущая feature-ветка содержит значительно более развитую WPF-архитектуру.
- Обнаружен риск в benchmark-скрипте: он оставлял модель загруженной на 10 минут и переходил к следующему кандидату без явной выгрузки и проверки.
- Создана изолированная ветка `fix/aster-ollama-benchmark-unload-1.0` от текущей ветки локальной валидации.
- В benchmark-скрипт добавлены: запрет старта при уже загруженных пользователем моделях, проверка посторонних загруженных моделей во время теста, выгрузка тестировавшейся модели и проверка её отсутствия в `/api/ps`.
- Обновлена документация процедуры benchmark.
- В CI workflow добавлена новая fix-ветка, чтобы она проходила автоматическую проверку.
- На момент записи: проверка синтаксиса PowerShell прошла; полный CI run ожидает завершения.
- Локальный запуск новой версии скрипта на компьютере пользователя ещё не выполнялся.

## Правила ведения журнала

Каждая новая запись должна содержать дату, цель, изменённые файлы, проверки, результат, commit и следующий шаг. Не записывать непроверенные предположения как выполненную работу.

## 2026-11-30 — дополнительная защита benchmark-отчёта

- При аудите обнаружено, что benchmark JSON сохранял значения всех переменных окружения `OLLAMA_*`, включая потенциально чувствительные.
- Изменено сохранение окружения: значения сохраняются только для ограниченного списка технических параметров; остальные значения заменяются на `[REDACTED]`.
- Изменение ожидает повторной проверки CI вместе с benchmark safety fix.

## 2026-11-30 — Benchmark abort and cleanup hardening

- A follow-up code review found that an unexpected externally loaded model was being recorded as an ordinary failed test, allowing the benchmark loop to continue attempting later cases.
- The benchmark now checks for external model activity outside the per-case error handler, stops remaining tests immediately, and unloads only the model being benchmarked when it is actually listed by Ollama.
- Unload verification failures are recorded in the JSON report and stop subsequent model tests; they are not silently ignored.
- The JSON report now includes a top-level fatal benchmark error field when safety checks abort the run.
- This is a static code change. Local Ollama runtime behavior remains unverified until tested on the user's computer.


## 2026-11-30 — Runtime inspection failure handling

- Повторно просмотрен полный `Measure-OllamaPerformance.ps1` после зелёного CI.
- Найден пограничный сценарий: если Ollama перестаёт отвечать на `/api/ps` между тестами, исключение могло выйти за пределы обработчика отдельного inference и не дать сохранить диагностический отчёт.
- Добавлена обработка ошибок runtime inspection до запуска очередной модели и между тестовыми случаями; при такой ошибке тестирование останавливается и причина включается в JSON.
- `OLLAMA_HOST` исключён из открытого allowlist окружения, так как пользовательское значение может содержать чувствительные сведения.
- Изменён файл: `windows-wpf/scripts/Measure-OllamaPerformance.ps1`.
- Commit: `ae1739bfe2c7a15f609a86a0d2121f6990720f93`.
- CI run `46508017116` запущен; на момент записи результат ещё не подтверждён.
- Локальная проверка Ollama не выполнялась.
- Следующий шаг: проверить полный CI; затем безопасно провести локальный тест при пустом `ollama ps`.


## 2026-11-30 — CI завершён для runtime-inspection guard

- CI run `46508017116` для commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93` завершился успешно.
- Подтверждены PowerShell syntax validation, .NET restore, ASTER Connect security tests, ASTER intelligence tests, Windows x64 publish, bundling и artifact upload.
- Изменения кода benchmark safety имеют CI-подтверждение.
- Следующий незакрытый критерий — ручной runtime-тест на Ollama пользователя. Он не выполнялся удалённым CI.
- Документационный commit `feb6a33e31a82426bd87298ccb95ea2e3dd20639` синхронизировал status, roadmap, audit, recovery, architecture и changelog.


## 2026-12-01 — ASTER INTELLIGENCE EVOLUTION 7.0: восстановление точки продолжения

- Проверена доступность публичного GitHub-репозитория и удалённые refs.
- Подтверждена активная WPF-линия `fix/aster-ollama-benchmark-unload-1.0`; её последний известный commit на момент проверки — `f8985a626b8bcdd410dd742a9bca3d87fd2debcb`.
- Подтверждены CI run `46508698555` (SUCCESS) для этого checkpoint и CI run `46508017116` (SUCCESS) для последнего известного кодового commit `ae1739b`.
- Обнаружено расхождение документации: корневой README описывал Electron-прототип 0.1 как единственную точку входа, хотя в репозитории есть отдельная WPF solution на .NET 10.
- Создана изолированная ветка `feature/aster-evolution-7-baseline-1.0` от `f8985a626b8bcdd410dd742a9bca3d87fd2debcb`.
- Commit `292ca50a8fddeaa1fc1190cbd5b9fbd2bf9c5351`: обновлён root README, чтобы различать актуальную WPF-линейку и ранний Electron-прототип.
- Обновлён `docs/DEVELOPMENT_STATUS.md`: зафиксирована новая рабочая ветка и безопасная точка продолжения.
- Локальная рабочая копия пользователя ранее удалена; новый путь не подтверждён.
- Локальный Git status, сборка на ноутбуке и Ollama runtime не проверялись.
- Следующий шаг: восстановить локальную копию в отдельном каталоге, выполнить read-only проверку Git/SDK/Ollama, затем при достаточных ресурсах провести ограниченный benchmark runtime-тест.

## 2026-12-01 — ASTER Evolution 8.0: первые изменения маршрутизации моделей

- Проверено, что ветка `feature/aster-evolution-8.0` существует и была идентична baseline `feature/aster-evolution-7-baseline-1.0` на commit `4050318365a5641fa7c3b2b13a586d6c65c6f6ce`.
- Проведён повторный просмотр `ChatWindow`, `AsterModelSelectionService`, `AsterInferenceRouter` и существующих unit tests.
- Подтверждено, что Coding-role уже реализована в model selection; добавлены три теста на выбор `qwen2.5-coder:3b`, fallback при отсутствии модели и отказ при недостатке RAM. Commit: `4056935beeb3330c4490219590bb813849b7c429`.
- Найден дефект маршрутизации: кодовые маркеры и сложность определялись только по короткому тексту пользователя, хотя вложенные исходники добавлялись в `promptText`. Поэтому просьба «проверь этот файл» могла не направить запрос в Coding-модель.
- Исправлено использование полного `promptText` при выборе профиля и Coding-модели. Commit: `fd5e28d81acf5750468d5479491dcc5c85a65632`.
- Добавлены unit tests для распознавания исходного кода в контексте вложения и обычного социального сообщения. Commit: `4a741cd1278b987017f7ce3e1ed594dc68b66c29`.
- Обновлён статус разработки. Commit: `98f96236a63ef3affe8ed7ac25e08155b093eb44`.
- Изменения ограничены одним runtime-файлом, двумя test-файлами и status/log документацией. Модели Ollama, локальные данные, default branch и `main` не затрагивались.
- Проверка CI для этих новых коммитов ещё не подтверждена через доступные сведения о статусах. Unit tests не объявляются пройденными до выполнения workflow.
- Локальная проверка на Windows/Ollama не выполнялась.
- Следующий шаг: получить результат CI; затем продолжить проверку model lifecycle и контрактов Model Hub. Не включать автоматическую выгрузку моделей принудительно и не трогать внешне загруженные модели.

## 2026-12-01 — ASTER Evolution 8.0: безопасное переключение моделей

- Проверены существующие тесты `AsterModelLifecycleService`: они подтверждают, что сервис выгружает только предыдущую модель, отмеченную как использованная самим ASTER, и проверяет её исчезновение из `/api/ps`.
- Установлено, что для новых настроек `EnableAutomaticModelUnload` был выключен по умолчанию, хотя целевая машина имеет ограниченный запас RAM.
- Для новых конфигураций включено автоматическое удаление только предыдущей ASTER-managed модели при переключении. Явное значение `false` в уже сохранённом пользовательском JSON остаётся без изменений; внешне загруженные модели не выгружаются.
- Обновлены подсказка и состояние чекбокса в настройках, чтобы объяснить границы безопасности. Изменения: `AiProviderSettings.cs`, `SettingsWindow.xaml`.
- Добавлен тест `AiProviderSettingsTests`, проверяющий безопасные значения по умолчанию.
- Commits: `f68b79994c673379b36528ee85a43dc60d17aa6c`, `53e701afa5c4abb9489e271c4307e983fffada6c`, `5b4e1550c7d2179276a778a78ab53c0b147fac13`.
- Документация статуса обновлена в commit `00cdb090edee01d8696277b802c1ee2eb09a61ea`.
- CI для текущего набора изменений пока не подтверждён доступным API статусов; тесты не объявляются пройденными.
- Сохранённое локально значение `EnableAutomaticModelUnload=false` останется выключенным после обновления. Это намеренно: ASTER не переписывает пользовательские настройки молча. Пользователь сможет включить режим в настройках ASTER.


## 2026-12-01 — Safety review: automatic model unload remains opt-in

- Re-reviewed the proposed default-on unload behavior against the actual Ollama lifecycle contract.
- Ollama does not expose whether another application has started using a model after ASTER originally loaded it. Tracking that ASTER first used a model is not sufficient proof that unloading it later cannot interrupt another client.
- Reverted the default for new settings to `EnableAutomaticModelUnload = false` and restored the unchecked UI state with an explicit warning. Users may still opt in manually.
- Updated the settings test to assert the conservative default. This preserves existing user settings and does not send any unload request to Ollama.
- This is a safety correction, not a removal of model lifecycle support. A future default-on design requires a cross-client lease/ownership protocol or another reliable usage guard.


## 2026-12-01 — CI feedback: source-code detection

- CI executed the new intelligence suite and exposed one failing assertion: `IsCodingTask_DetectsSourceCodeIncludedInAttachmentContext` did not recognize a C# declaration because the marker list covered Russian `класс` but not the English C# keyword `class`.
- Expanded code markers to recognize common source constructs (class/namespace/using/public/private/void/return/async/await/def/import). This is a targeted fix to the failing test; final validation remains pending.
- The automatic model-unload default was restored to opt-in in commit `edfa8d00452fc04485a272b4090898ba6f28f195` because Ollama does not provide a reliable cross-client active-use lease.


## 2026-12-01 — CI feedback: XAML settings control

- The CI run for the conservative model-unload setting caught a malformed XAML CheckBox closure around the new Coding model field. The field had been inserted as a child of the CheckBox.
- Closed the CheckBox as a self-closing control so the Coding model label and TextBox are sibling controls in the Ollama settings StackPanel. The latest CI run must verify the corrected XAML and all tests.


## 2026-12-01 — повторный аудит Model Hub и подтверждение CI Evolution 8.0

- Подтверждена вершина `feature/aster-evolution-8.0`: `765864f3bcfd083bf19f7b6bbb1604a6733fe5d6` (`fix(settings): correct coding model XAML layout`).
- Сравнение с `feature/aster-evolution-7-baseline-1.0`: 22 commits ahead, 0 behind. `main` не изменялся.
- CI run `46624532261` для актуального commit завершился SUCCESS: PowerShell validation, .NET restore, ASTER Connect security tests, ASTER intelligence tests, Windows x64 publish и загрузка артефактов завершились успешно.
- Повторно изучены `AsterModelSelectionService`, `AsterInferenceRouter`, `AsterModelLifecycleService`, `OllamaChatClient`, `OllamaConnectionMonitor`, `AsterResourceIntelligenceService` и связанные тесты.
- Подтверждены существующие возможности: discovery через `/api/tags`, snapshot installed/loaded через `/api/ps`, последовательная очередь model requests, Fast/Deep/Coding routing и консервативный opt-in unload.
- Найден архитектурный предел текущего Model Hub: выбор модели остаётся Qwen-centric; общего provider-neutral контракта, универсального capability catalog и независимых provider adapters пока нет.
- Safety decision: `EnableAutomaticModelUnload` остаётся `false` по умолчанию. Ollama не предоставляет достоверного cross-client lease, поэтому ASTER не может безопасно предположить, что модель, ранее использованная ASTER, больше не нужна другому приложению.
- Локальная рабочая копия и локальный Ollama runtime не проверялись; CI не заменяет проверку на Windows-компьютере пользователя.
- Следующий шаг: ввести минимальные provider-neutral Model Hub contracts в Core и подключить их к существующему Ollama пути без параллельного дублирования клиента.


## 2026-12-01 — Provider-neutral Model Hub: первый рабочий срез

- Созданы Core-контракты: `IAiModelProvider`, `AiModelDescriptor`, `AiModelCapability`, chat request/response и provider health.
- Реализован `OllamaModelProvider` с read-only health check, model discovery через существующий lifecycle snapshot, mapping capability metadata и chat execution.
- Основной `ChatWindow` переведён на `IAiModelProvider`; обработка пустого ответа и retry после восстановления соединения используют тот же адаптер.
- `OllamaChatClient` расширен injection-параметрами `HttpClient` и `AsterModelLifecycleService`, что позволило тестировать адаптер без реального Ollama и не дублировать HTTP-клиент.
- Добавлен `AiModelCapabilityRouter` с фильтрацией по требуемым возможностям, установленным моделям, preferred provider/model и RAM safety floor. При нехватке RAM он рассматривает только модели, для которых `/api/ps` подтвердил `IsLoaded == true`; неизвестное состояние не считается безопасным.
- Добавлены `OllamaModelProviderTests` и `AiModelCapabilityRouterTests`.
- CI run `46631367950` для промежуточного commit `fe239d6b` подтвердил provider adapter tests; CI run `46631941936` для commit `ef694bd41142f034ad4f23e10d31890ecd627cff` завершился SUCCESS целиком: 5 security tests, intelligence tests, Windows x64 publish, connector bundling и artifact upload.
- В ходе первого тестового запуска CI обнаружил дублирующее объявление test HTTP handler; ошибка исправлена отдельным commit `fe239d6b`, повторный запуск прошёл.
- Изменения находятся только в `feature/aster-evolution-8.0`; сравнение с baseline — 29 commits ahead, 0 behind. `main` не затронут.
- Автоматическая выгрузка моделей остаётся opt-in. Ни один локальный Ollama model lifecycle не запускался из удалённой среды.
- Следующий шаг: добавить provider registry, интегрировать capability routing в текущую task-role policy и затем выполнить локальный runtime-тест на компьютере пользователя.


## 2026-12-01 — Центральный AiModelHub и capability routing

- Добавлены `AiModelProviderRegistry` и `AiModelHub` в Core. Registry обеспечивает уникальные case-insensitive provider IDs; Hub объединяет discovery, health checks, capability selection и chat dispatch.
- Основной `ChatWindow` переведён с прямого вызова `OllamaModelProvider` на центральный `AiModelHub`. Все основные и recovery/retry запросы проходят через Hub.
- `AsterModelSelectionService` подключён к provider-neutral `AiModelCapabilityRouter` для Coding-role выбора; прежний Fast/Deep fallback сохранён для совместимости.
- Добавлены `AiModelHubTests` на объединение каталогов, health checks, dispatch по provider ID, duplicate ID rejection и unknown provider handling.
- CI для промежуточного commit `5b9bbb21538e98164951de5c478eda34b36e7dbb` выявил несовместимость method-group с optional parameters в `Select`; заменено на явную lambda в commit `698d896bc8206de38947655587e69261286b60d7`.
- Промежуточный commit `cc522946c942bdf3edf70c46de3afecb7ef32a3d` оставил два retry вызова на старом идентификаторе `provider`; исправлено в `d02d0949a346b461f45c9d750ad0be36caea8a48`, все тесты последнего CI run прошли.
- CI run `46633026149` на commit `d02d0949` подтвердил security tests, intelligence tests, Windows x64 publish и ASTER Connect bundling; на момент записи upload standalone Connect artifact ещё выполнялся.
- Сравнение с baseline `feature/aster-evolution-7-baseline-1.0`: 38 commits ahead, 0 behind. `main` не затронут.
- Следующий gate: завершение CI и реальная проверка на Windows/Ollama пользователя. До этого Model Hub остаётся TESTING.


## 2026-12-01 — CI подтверждён для центрального Model Hub

- Workflow run `46633026149` для commit `d02d0949a346b461f45c9d750ad0be36caea8a48` завершился SUCCESS.
- Успешны: 5 ASTER Connect security tests, весь ASTER intelligence test suite, self-contained Connect publish, Windows x64 application publish, bundling и оба artifact uploads.
- Windows artifact `15481050919`, SHA256 `14271e2ac4f439d32716ca091b806e7b8d767e57a649354e344de8f37b838c72`.
- ASTER Connect artifact `15480641295`, SHA256 `8f3fe88b3c817a66916d3564261a3615959cd80f42f12a6a73f8a39e13774fd4`.
- Код центрального Model Hub и подключение основного чата к `AiModelHub` прошли CI. Это не заменяет локальную проверку на Windows/Ollama пользователя.
- Model Hub остаётся `TESTING` до локального runtime-сценария, проверки `ollama ps` и безопасного переключения моделей на целевой машине.


## 2026-12-01 — Model Hub checkpoint: CI полностью завершён

- Подтверждён полный SUCCESS workflow run `46633026149` для code commit `d02d0949a346b461f45c9d750ad0be36caea8a48`.
- Успешны все шаги: PowerShell validation, .NET restore, 5 ASTER Connect security tests, ASTER intelligence tests, self-contained connector publish, Windows x64 app publish, bundling и оба artifact uploads.
- Artifact `ASTER-AI-Workstation-1.0-music-control-win-x64`: ID `15481050919`, SHA256 `14271e2ac4f439d32716ca091b806e7b8d767e57a649354e344de8f37b838c72`.
- Artifact `ASTER-Connect-0.7-win-x64-self-contained`: ID `15480641295`, SHA256 `8f3fe88b3c817a66916d3564261a3615959cd80f42f12a6a73f8a39e13774fd4`.
- `feature/aster-evolution-8.0` остаётся изолированной; `main` не изменялся. Ветка на момент текущего документационного checkpoint — 43 commits ahead, 0 behind baseline.
- Model Hub P0 по исходному коду и CI реализован на первом provider-neutral срезе, но остаётся TESTING до локального runtime-подтверждения Ollama и безопасного переключения на целевом ноутбуке.
