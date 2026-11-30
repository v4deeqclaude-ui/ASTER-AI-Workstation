# ASTER — дорожная карта

Порядок уточняется после каждого аудита и проверки зависимостей. Этапы ниже — последовательность, а не обещание сроков.

## Фаза 0. Стабилизация и восстановление
- [x] Проверить актуальную ветку и удалённое состояние.
- [x] Провести первичный read-only аудит архитектуры.
- [x] Создать центральные документы состояния и восстановления.
- [ ] Подтвердить CI для benchmark safety fix.
- [ ] Выполнить ручную проверку benchmark на локальном Ollama.

## Фаза 1. Надёжность локальных моделей
- [x] Существующая последовательная очередь model requests.
- [x] Проверка доступной RAM перед benchmark inference.
- [x] Добавить проверку отсутствия ранее загруженных моделей.
- [x] Добавить выгрузку и проверку модели после тестового набора.
- [ ] Проверить поведение на реальном Ollama 0.40.19.
- [ ] Свести пользовательские результаты Qwen/Gemma/Phi/Coder в единый benchmark.
- [ ] Добавить отдельные тесты на сложный C# / Unity code repair.

## Фаза 2. Архитектурный фундамент
- [ ] Описать provider-neutral contracts.
- [ ] Отделить Model Hub от Ollama-specific клиента.
- [ ] Уточнить lifecycle, cancellation, timeout и error contracts.
- [ ] Определить динамическую политику контекста и токенов.
- [ ] Проверить permission boundary для каждого инструмента.

## Фаза 3. CORE и автономные задачи
- [ ] Согласовать единые task states и development states.
- [ ] Проверить восстановление после аварийного завершения.
- [ ] Проверить идемпотентность и защиту от повторного side effect.
- [ ] Добавить проверяемый permission broker.
- [ ] Проверить injection boundaries для MCP, файлов и внешних данных.

## Фаза 4. Code Engine и workbenches
- [ ] Проверить полный цикл изменения кода: diff, build, tests, rollback.
- [ ] Стабилизировать Unity workspace на поддерживаемых версиях Unity.
- [ ] Стабилизировать Blender workspace и round-trip import/export.
- [ ] Проверить GitHub workspace и FL Studio connector на реальных пользовательских сценариях.

## Фаза 5. Creative Studio
- [ ] Image Studio: генерация, редактирование, face replacement, retouch, restoration, upscaling, inpainting, multi-reference.
- [ ] Video Studio: montage/render pipeline, captions, audio tracks, frame enhancement, optional remote generation.
- [ ] Audio Studio: speech recognition, speech synthesis, cleanup and audio processing.
- [ ] Общие project assets, jobs, cancellation, progress and export contracts.

## Фаза 6. Интеграция и выпуск
- [ ] Сквозные integration tests.
- [ ] Ручные тесты на целевом Windows 11 устройстве.
- [ ] Проверка установщика, обновления и миграции данных.
- [ ] Документация пользователя и разработчика.
- [ ] Release candidate и только затем стабильный выпуск.

## Правило перехода

Не переходить к следующей фазе по факту наличия файлов или экранов. Требуются критерии приёмки, тесты и подтверждение зависимостей.
