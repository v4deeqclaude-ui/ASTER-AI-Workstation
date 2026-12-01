# ASTER AI Workstation

Русскоязычная интеллектуальная рабочая станция для Windows 11. Репозиторий содержит две линии приложения: ранний Electron-прототип в корне и развиваемую WPF-версию в каталоге `windows-wpf`.

## Актуальная рабочая линия: WPF / .NET 10

Для текущей разработки ASTER используйте WPF solution:

`windows-wpf/ASTER.Workstation.sln`

Основное приложение:

`windows-wpf/src/ASTER.Workstation.App/ASTER.Workstation.App.csproj`

### Требования

- Windows 11 x64.
- .NET 10 SDK.
- Для локальных AI-моделей — отдельно установленный и запущенный Ollama (если выбран локальный сценарий).

### Восстановление, сборка и запуск

Из корня репозитория в PowerShell:

```powershell
dotnet --info
dotnet restore .\windows-wpf\ASTER.Workstation.sln
dotnet build .\windows-wpf\ASTER.Workstation.sln -c Release
dotnet run --project .\windows-wpf\src\ASTER.Workstation.App\ASTER.Workstation.App.csproj
```

Публикация Windows x64 выполняется workflow GitHub Actions `.github/workflows/build-wpf.yml`. Он запускает проверку PowerShell-скриптов, .NET restore, тесты ASTER Connect и ASTER Intelligence, затем публикует WPF-приложение и ASTER Connect и загружает артефакты.

## Структура репозитория

- `windows-wpf/` — текущая WPF-линия ASTER на C# / .NET 10.
- `services/ASTER.Connect/` — отдельный сервис подключения и интеграций.
- `docs/` — архитектура, аудит, дорожная карта, безопасность, benchmark и состояние разработки.
- `src/`, `package.json` в корне — ранний Electron-прототип 0.1; эти файлы не являются точкой входа для текущей WPF-разработки.

## Текущее состояние и правила разработки

Перед продолжением работы изучите:

1. `docs/DEVELOPMENT_STATUS.md`
2. `docs/DEVELOPMENT_LOG.md`
3. `docs/ROADMAP.md`
4. `docs/ARCHITECTURE.md`
5. `docs/DEPENDENCY_MAP.md`
6. `docs/RECOVERY.md`

На 1 декабря 2026 года активная проверенная линия разработки — `fix/aster-ollama-benchmark-unload-1.0`. Не считайте `main` автоматически актуальной WPF-версией: сначала сравните ветки и CI. Не выполняйте массовые слияния веток.

## Основные принципы

- Сохранять существующие функции и пользовательские данные.
- Разрабатывать небольшими независимыми этапами.
- Проверять изменения сборкой и тестами.
- Не объявлять функции готовыми без подтверждения.
- Не хранить API-ключи и другие секреты в Git.
- Не сливать feature-ветки в `main` без отдельной проверки и решения.

Подробная точка продолжения разработки находится в `docs/DEVELOPMENT_STATUS.md`.
