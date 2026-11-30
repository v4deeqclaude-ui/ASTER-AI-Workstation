# ASTER — первичный архитектурный аудит

**Дата:** 2026-11-30  
**Исследуемая ветка:** `feature/aster-local-model-validation-1.0` и fix-ветка benchmark safety  
**Метод:** read-only анализ удалённого GitHub-дерева, исходников, документации и CI. Локальная рабочая копия и пользовательский компьютер не инспектировались.

## 1. Репозиторий и Git

- Репозиторий публичный.
- Default branch — `main`.
- На `main` присутствуют ранние Electron-файлы и ограниченная WPF-часть; root README описывает версию 0.1.
- Актуальная ветка локальной интеллектуальной разработки — `feature/aster-local-model-validation-1.0`; её последний commit на момент аудита — `ce1da9d`.
- В репозитории много параллельных feature-веток. Их нельзя автоматически считать интегрированными в `main`.
- В ответе GitHub API все проверенные ветки, включая `main`, имели `protected=false`. Это означает отсутствие подтверждённой защиты веток на уровне GitHub.
- Необходимо определить единую политику интеграции и не выполнять массовое слияние веток.

## 2. Текущая WPF-структура

Solution: `windows-wpf/ASTER.Workstation.sln`.

Проекты:
- `ASTER.Workstation.App` — WPF UI, чат и большая часть текущих AI-сервисов.
- `ASTER.Workstation.Core` — базовые модели, интерфейсы и пути приложения.
- `ASTER.Workstation.Data` — SQLite и репозитории.
- `ASTER.Workstation.Projects` — сканирование и контекст проектов.

Target framework приложения: `net10.0-windows`, `UseWPF=true`.

**Наблюдение:** большое количество интеллектуальных сервисов размещено внутри `ASTER.Workstation.App`. Для раннего этапа это допустимо, но по мере развития следует отделять application orchestration, domain contracts, providers и integration adapters без массового переписывания.

## 3. Уже существующие компоненты

В дереве исследуемой ветки обнаружены:
- Intent analysis, reasoning, inference routing и model selection.
- Performance/resource intelligence и последовательная очередь запросов локальных моделей.
- Ollama chat, connection monitor, auto starter, embedding client и model lifecycle service.
- Memory service и memory curator.
- Task planner, dependency planner/store и task execution ledger.
- Response quality/completion guards и logic verification.
- Skill runtime и tool relevance.
- MCP runtime, Streamable HTTP client, server selection и secret store.
- GitHub OAuth/workspace.
- Unity и Blender project context/workspaces.
- FL Studio connector и music workspace.
- ASTER Connect service и отдельные security tests.

Наличие исходников не означает, что каждая интеграция прошла ручную проверку в установленной у пользователя программе.

## 4. Отсутствующие или не подтверждённые модули

В текущем дереве исследуемой ветки не обнаружены полноценные самостоятельные модули:
- ASTER Image Studio.
- ASTER Video Studio.
- ASTER Audio Studio.

Их не следует объявлять реализованными по наличию общих creative-intelligence сервисов или пунктов интерфейса.

Универсальный provider-independent Model Hub также нельзя считать завершённым: текущий выбор моделей и Ollama-клиент уже существуют, но полноценная абстракция множества локальных и облачных провайдеров требует отдельной проверки и проектирования.

## 5. AI-маршрутизация и ресурсы

- `AsterModelSelectionService` выбирает только установленные модели.
- Автоматический выбор ограничен семейством Qwen.
- Порог быстрой модели — 6.5 GiB свободной RAM; глубокого профиля — 11 GiB.
- `AsterInferenceRouter` выбирает профиль thinking и бюджет ответа детерминированно по текстовым маркерам и intent analysis.
- `AsterResourceIntelligenceService` предоставляет одну общую очередь model calls.
- `AsterModelLifecycleService` отслеживает только модели, которыми управляла сама ASTER; автоматическая выгрузка требует opt-in.

Это полезная база для ограниченного оборудования, но не полноценная оценка качества модели. Маркерная маршрутизация и фиксированные бюджеты токенов не заменяют benchmark и динамическое управление контекстом.

## 6. Выполнение задач

`AsterTaskExecutionService` хранит задачи, шаги и действия в SQLite. Есть статусы ожидания подтверждения/проверки, проверка зависимостей, защита от повторного выполнения внешних операций и отдельная процедура подтверждения результата.

Это важная основа автономного выполнения. Следующий аудит должен проверить все места, где инструменты вызываются, и убедиться, что реальные side effects всегда проходят через разрешения и подтверждение.

## 7. Тесты и CI

Workflow `.github/workflows/build-wpf.yml`:
- проверяет синтаксис PowerShell benchmark/install scripts;
- восстанавливает .NET зависимости;
- запускает ASTER Connect security tests;
- запускает ASTER intelligence tests;
- публикует ASTER Connect и WPF app для Windows x64;
- проверяет bundle и загружает артефакты.

Для базового commit `ce1da9d` CI завершился успешно. Документация на том этапе сообщает 259 intelligence tests и 5 ASTER Connect security tests. Текущие числа нужно брать из свежего CI, а не считать постоянными.

CI не проверяет работу на локальном Ollama пользователя, Unity Editor, Blender или FL Studio.

## 8. Документация и несоответствия

- Root README описывает ранний Electron этап и не отражает актуальную WPF feature-ветку.
- `windows-wpf/docs/ARCHITECTURE.md` описывает текущий AI transport как Ollama-only; это соответствует исследованной архитектуре этой ветки, но не всей долгосрочной цели ASTER.
- Документ локальной валидации содержит исторический hardware snapshot; его нельзя считать live-измерением.
- До этого аудита отсутствовал единый файл состояния разработки.

## 9. Приоритетные риски

1. Параллельные ветки и устаревший default branch могут привести к случайной работе не на той линии разработки.
2. Отсутствие branch protection повышает риск случайной записи в `main`.
3. Слишком много сервисов сосредоточено в WPF App project.
4. Benchmark-скрипт ранее не гарантировал выгрузку модели между кандидатами. Исправление внесено в отдельной fix-ветке; ожидается CI и ручная проверка.
5. Benchmark-отчёт ранее сохранял все значения переменных `OLLAMA_*`. Исправление ограничило незасекреченные значения allowlist-ом; остальные значения записываются как `[REDACTED]`. Изменение требует CI и ручной проверки.
6. Результаты локальных тестов моделей пока не сведены в единый воспроизводимый отчёт.
7. Полноценные Image/Video/Audio Studio ещё предстоит проектировать и реализовывать отдельными этапами.

## 10. Вывод

Фактическая база ASTER существенно продвинулась: это уже не только чат, а WPF-приложение с локальной модельной маршрутизацией, памятью, планированием задач, MCP и специализированными workspaces. Следующий правильный шаг — стабилизировать и документировать существующие компоненты, затем расширять архитектуру через небольшие проверяемые этапы. Массовое создание всех Studio-модулей сейчас нецелесообразно.


## 11. Обновление проверки benchmark safety — 2026-11-30

После первичного аудита изменения в `fix/aster-ollama-benchmark-unload-1.0` прошли полный CI на commit `d56621210b57e9e073e88c585ecb97bafdb29281` (run `46507334222`): PowerShell syntax checks, .NET restore, ASTER Connect security tests, intelligence tests, Windows x64 publish и bundle validation завершились успешно.

В последующем code review выявлен ещё один пограничный случай: отказ `/api/ps` во время тестового цикла мог завершить скрипт до записи JSON/CSV отчёта. Commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93` добавляет обработку ошибок проверки runtime до запуска каждой модели и между тестами. Также `OLLAMA_HOST` исключён из открытого allowlist переменных окружения, чтобы не сохранять потенциально чувствительное значение.

Для commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93` запущен новый CI run `46508017116`; на момент этого обновления он ожидает выполнения/завершения. Поэтому этот последний кодовый commit пока не имеет статуса VERIFIED.

Ручной запуск на Ollama пользователя всё ещё не выполнялся. Не подтверждены фактическая выгрузка модели, корректное поведение при остановке сервера и содержимое отчёта на целевом ноутбуке.


## 12. Итог CI для benchmark safety — 2026-11-30

- Commit `d56621210b57e9e073e88c585ecb97bafdb29281`: полный CI SUCCESS, run `46507334222`.
- Commit `ae1739bfe2c7a15f609a86a0d2121f6990720f93`: полный CI SUCCESS, run `46508017116`.
- Для последнего кодового commit успешно прошли PowerShell syntax validation, .NET restore, ASTER Connect security tests, ASTER intelligence tests, Windows x64 publish, bundling и upload artifacts.
- Текущий HEAD `feb6a33e31a82426bd87298ccb95ea2e3dd20639` — документационная синхронизация; код benchmark после CI не менялся.
- Статус локального Ollama runtime: NOT VERIFIED. Требуется ручной прогон на компьютере пользователя.
