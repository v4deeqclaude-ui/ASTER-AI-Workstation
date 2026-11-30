[CmdletBinding()]
param(
    [string]$Endpoint = "http://localhost:11434",
    [double]$MinimumFreeDiskGB = 12,
    [string[]]$Models = @("qwen3.5:4b", "gemma3:4b")
)

$ErrorActionPreference = "Stop"
$Endpoint = $Endpoint.TrimEnd("/")

function Get-OllamaModelStorePath {
    foreach ($scope in @(
        [System.EnvironmentVariableTarget]::Process,
        [System.EnvironmentVariableTarget]::User,
        [System.EnvironmentVariableTarget]::Machine
    )) {
        $value = [Environment]::GetEnvironmentVariable("OLLAMA_MODELS", $scope)
        if (-not [string]::IsNullOrWhiteSpace($value)) {
            return [Environment]::ExpandEnvironmentVariables($value.Trim())
        }
    }

    return Join-Path $env:USERPROFILE ".ollama\models"
}

function Get-InstalledModelNames {
    param([Parameter(Mandatory = $true)][string]$ApiEndpoint)

    $tags = Invoke-RestMethod -Uri "$ApiEndpoint/api/tags" -TimeoutSec 15
    return @($tags.models | ForEach-Object { [string]$_.name } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

Write-Host "ASTER — безопасная загрузка локальных моделей Ollama" -ForegroundColor Cyan
Write-Host "Будут загружены только отсутствующие модели. Запуск моделей и изменение настроек не выполняются."
Write-Host "Endpoint: $Endpoint"

$ollama = Get-Command "ollama" -ErrorAction SilentlyContinue
if ($null -eq $ollama) {
    throw "Команда ollama не найдена в PATH. Установи Ollama из https://ollama.com/download и повтори запуск."
}

$versionOutput = (& $ollama.Source --version 2>&1 | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Не удалось определить версию Ollama: $versionOutput"
}
Write-Host "Ollama: $versionOutput"

# Read-only resource snapshot. RAM is reported for later inference planning;
# model downloads are gated by disk space, not by currently free RAM.
$os = Get-CimInstance Win32_OperatingSystem
$totalRamGB = [math]::Round(([double]$os.TotalVisibleMemorySize * 1KB / 1GB), 2)
$freeRamGB = [math]::Round(([double]$os.FreePhysicalMemory * 1KB / 1GB), 2)
Write-Host "ОЗУ всего: $totalRamGB GB"
Write-Host "Свободно ОЗУ сейчас: $freeRamGB GB"
if ($freeRamGB -lt 6.5) {
    Write-Host "ПРЕДУПРЕЖДЕНИЕ: свободной RAM меньше 6.5 GB. Скачивание допустимо, но запуск/тест 4B-моделей пока не выполнять." -ForegroundColor Yellow
}
else {
    Write-Host "Свободной RAM достаточно для перехода к отдельному контролируемому тесту 4B (после загрузки)." -ForegroundColor Green
}

try {
    $apiVersion = Invoke-RestMethod -Uri "$Endpoint/api/version" -TimeoutSec 10
    $installed = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    Write-Host "Уже установленные модели: $($installed -join ", ")"
    try {
        $running = Invoke-RestMethod -Uri "$Endpoint/api/ps" -TimeoutSec 10
        $runningNames = @($running.models | ForEach-Object { [string]$_.name })
        if ($runningNames.Count -eq 0) {
            Write-Host "Сейчас загруженных в RAM моделей Ollama нет."
        }
        else {
            Write-Host "Сейчас активны модели Ollama: $($runningNames -join ', ')"
        }
    }
    catch {
        Write-Host "Не удалось получить список активных моделей /api/ps: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}
catch {
    throw "Ollama API недоступен по адресу $Endpoint. Скрипт не будет запускать Ollama автоматически и ничего не изменит. Подробности: $($_.Exception.Message)"
}

$modelStore = Get-OllamaModelStorePath
if (-not [System.IO.Path]::IsPathRooted($modelStore)) {
    throw "Путь хранилища моделей не абсолютный: $modelStore. Проверь OLLAMA_MODELS вручную."
}

$driveRoot = [System.IO.Path]::GetPathRoot($modelStore)
if ([string]::IsNullOrWhiteSpace($driveRoot)) {
    throw "Не удалось определить диск хранилища моделей: $modelStore"
}
$deviceId = $driveRoot.TrimEnd("\")
$disk = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$deviceId'"
if ($null -eq $disk) {
    throw "Не удалось проверить свободное место на диске $deviceId."
}

$freeDiskGB = [math]::Round(([double]$disk.FreeSpace / 1GB), 2)
Write-Host "Хранилище моделей: $modelStore"
Write-Host "Свободно на диске $deviceId : $freeDiskGB GB"

if ($freeDiskGB -lt $MinimumFreeDiskGB) {
    throw "Недостаточно свободного места. Требуется минимум $MinimumFreeDiskGB GB. Модели не загружались."
}

$allowedModels = @("qwen3.5:4b", "gemma3:4b")
foreach ($model in $Models) {
    if ($allowedModels -notcontains $model) {
        throw "Модель '$model' не входит в проверенный список этого скрипта. Разрешены: $($allowedModels -join ', ')."
    }
}

foreach ($model in $Models) {
    $currentInstalled = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    if ($currentInstalled -contains $model) {
        Write-Host "Уже установлена: $model — пропускаю." -ForegroundColor Yellow
        continue
    }

    Write-Host ""
    Write-Host "Загружаю $model. Другие модели не запускаются." -ForegroundColor Cyan
    & $ollama.Source pull $model
    if ($LASTEXITCODE -ne 0) {
        throw "Загрузка $model завершилась с кодом $LASTEXITCODE. Следующие модели не загружались."
    }

    $verified = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    if ($verified -notcontains $model) {
        throw "Ollama завершила pull, но модель $model не появилась в /api/tags. Проверь каталог вручную."
    }

    Write-Host "Подтверждена установка: $model" -ForegroundColor Green
}

$finalModels = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
Write-Host ""
Write-Host "Проверка завершена. Найденные целевые модели:" -ForegroundColor Green
foreach ($model in $Models) {
    if ($finalModels -contains $model) {
        Write-Host "  INSTALLED  $model"
    }
    else {
        Write-Host "  MISSING    $model" -ForegroundColor Yellow
    }
}

Write-Host ""
Write-Host "Важно: скрипт только скачивает модели. Он не загружает их в RAM, не запускает inference, не удаляет старые модели, не обновляет Ollama и не меняет настройки Windows."
Write-Host "Перед тестированием каждой 4B-модели отдельно проверь свободную RAM. Не запускай обе модели одновременно."
