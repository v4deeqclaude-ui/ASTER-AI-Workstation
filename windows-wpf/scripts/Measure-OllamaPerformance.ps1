[CmdletBinding()]
param(
    [string]$Endpoint = "http://localhost:11434",
    [string[]]$CandidateModels = @("qwen3:1.7b", "qwen3.5:2b", "qwen3.5:4b", "gemma3:4b", "qwen3.5:9b"),
    [int]$ContextTokens = 4096,
    [int]$MaxOutputTokens = 256,
    [int]$TimeoutSeconds = 600
)
$ErrorActionPreference = "Stop"
$Endpoint = $Endpoint.TrimEnd("/")

function Invoke-OllamaApi {
    param([Parameter(Mandatory = $true)][string]$Uri, [hashtable]$Body)
    $json = $Body | ConvertTo-Json -Depth 20 -Compress
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
    Invoke-RestMethod -Uri $Uri -Method Post -ContentType "application/json; charset=utf-8" -Body $bytes -TimeoutSec $TimeoutSeconds
}

function Get-OllamaProcessSnapshot {
    $processes = @(Get-Process -Name "ollama" -ErrorAction SilentlyContinue)
    $workingSet = 0L
    $cpuMilliseconds = 0.0
    foreach ($process in $processes) {
        $workingSet += [long]$process.WorkingSet64
        $cpuMilliseconds += $process.TotalProcessorTime.TotalMilliseconds
    }
    $os = Get-CimInstance Win32_OperatingSystem
    [pscustomobject]@{
        OllamaProcessCount = $processes.Count
        OllamaWorkingSetMB = [math]::Round($workingSet / 1MB, 1)
        OllamaCpuMilliseconds = [math]::Round($cpuMilliseconds, 1)
        AvailablePhysicalMemoryMB = [math]::Round(([double]$os.FreePhysicalMemory * 1KB) / 1MB, 1)
    }
}

function Get-LoadedOllamaModels {
    param([Parameter(Mandatory = $true)][string]$ApiEndpoint)

    $running = Invoke-RestMethod -Uri "$ApiEndpoint/api/ps" -TimeoutSec 10
    return @($running.models | ForEach-Object { [string]$_.name } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

function Stop-OllamaModelAndVerify {
    param(
        [Parameter(Mandatory = $true)][string]$ApiEndpoint,
        [Parameter(Mandatory = $true)][string]$Model
    )

    $payload = @{
        model = $Model
        prompt = ""
        stream = $false
        keep_alive = 0
    } | ConvertTo-Json -Compress
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
    $response = Invoke-RestMethod -Uri "$ApiEndpoint/api/generate" -Method Post -ContentType "application/json; charset=utf-8" -Body $bytes -TimeoutSec 30

    if ($null -eq $response -or $response.done -ne $true) {
        throw "Ollama did not confirm unload completion for $Model."
    }

    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        $loaded = @(Get-LoadedOllamaModels -ApiEndpoint $ApiEndpoint)
        if ($loaded -notcontains $Model) {
            return
        }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)

    throw "Ollama confirmed the unload request, but $Model is still listed in /api/ps."
}

function Get-MinimumAvailableMemoryMB {
    param([Parameter(Mandatory = $true)][string]$Model)
    if ($Model -match '(?i)qwen3\.5:9b') { return 11264 }
    if ($Model -match '(?i)qwen3\.5:4b') { return 6656 }
    if ($Model -match '(?i)qwen3\.5:2b') { return 4608 }
    if ($Model -match '(?i)qwen3:1\.7b') { return 3072 }
    return 6656
}

function Invoke-BenchmarkCase {
    param([string]$Model, [string]$CaseName, [string]$Prompt, [object[]]$Messages, [bool]$Think, [int]$OutputLimit)
    $before = Get-OllamaProcessSnapshot
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $requestMessages = @(@{ role = "user"; content = $Prompt })
    if ($null -ne $Messages -and $Messages.Count -gt 0) {
        $requestMessages = $Messages
    }
    $body = @{
        model = $Model
        messages = $requestMessages
        stream = $false
        think = $Think
        keep_alive = "10m"
        options = @{ num_ctx = $ContextTokens; num_predict = $OutputLimit }
    }
    if ($Think) {
        $body.options.temperature = 0.6
        $body.options.top_p = 0.95
        $body.options.top_k = 20
    }
    else {
        $body.options.temperature = 0.7
        $body.options.top_p = 0.8
        $body.options.top_k = 20
    }
    $response = Invoke-OllamaApi -Uri "$Endpoint/api/chat" -Body $body
    $timer.Stop()
    $after = Get-OllamaProcessSnapshot
    $evalCount = 0
    $evalDuration = 0.0
    $loadDuration = 0.0
    $totalDuration = 0.0
    if ($null -ne $response.eval_count) { $evalCount = [int]$response.eval_count }
    if ($null -ne $response.eval_duration) { $evalDuration = [double]$response.eval_duration }
    if ($null -ne $response.load_duration) { $loadDuration = [double]$response.load_duration }
    if ($null -ne $response.total_duration) { $totalDuration = [double]$response.total_duration }
    $tokensPerSecond = 0.0
    if ($evalDuration -gt 0) { $tokensPerSecond = $evalCount / ($evalDuration / 1000000000.0) }
    [pscustomobject]@{
        Model = $Model
        Test = $CaseName
        Think = $Think
        WallMilliseconds = [math]::Round($timer.Elapsed.TotalMilliseconds, 0)
        OllamaTotalMilliseconds = [math]::Round($totalDuration / 1000000.0, 0)
        ModelLoadMilliseconds = [math]::Round($loadDuration / 1000000.0, 0)
        GeneratedTokens = $evalCount
        TokensPerSecond = [math]::Round($tokensPerSecond, 2)
        QueueAndOtherMilliseconds = [math]::Round([math]::Max(0, $timer.Elapsed.TotalMilliseconds - ($totalDuration / 1000000.0)), 0)
        AvailableRamBeforeMB = $before.AvailablePhysicalMemoryMB
        AvailableRamAfterMB = $after.AvailablePhysicalMemoryMB
        OllamaRamBeforeMB = $before.OllamaWorkingSetMB
        OllamaRamAfterMB = $after.OllamaWorkingSetMB
        OllamaCpuMillisecondsDelta = [math]::Round(($after.OllamaCpuMilliseconds - $before.OllamaCpuMilliseconds), 0)
        Answer = [string]$response.message.content
        ThinkingReturnedSeparately = -not [string]::IsNullOrWhiteSpace([string]$response.message.thinking)
    }
}

Write-Host "ASTER Ollama Benchmark — safe diagnostics (no model downloads or configuration changes)" -ForegroundColor Cyan
Write-Host "Endpoint: $Endpoint"
Write-Host "Context: $ContextTokens tokens; max output: $MaxOutputTokens tokens"
try {
    $version = Invoke-RestMethod -Uri "$Endpoint/api/version" -TimeoutSec 10
    $tags = Invoke-RestMethod -Uri "$Endpoint/api/tags" -TimeoutSec 10
}
catch {
    throw "Не удалось связаться с Ollama по адресу $Endpoint. Скрипт не будет запускать второй экземпляр и ничего не изменит. Подробности: $($_.Exception.Message)"
}
$installed = @($tags.models | ForEach-Object { [string]$_.name })

# Do not interfere with models that the user or another application already loaded.
# The benchmark only tests an initially idle Ollama runtime and unloads each model it starts.
$initiallyLoadedModels = @(Get-LoadedOllamaModels -ApiEndpoint $Endpoint)
if ($initiallyLoadedModels.Count -gt 0) {
    $loadedList = $initiallyLoadedModels -join ", "
    throw "Ollama already has loaded model(s): $loadedList. The benchmark will not unload or run alongside models started outside this script. Run 'ollama ps', unload them manually if appropriate, then retry."
}
$selected = @()
foreach ($candidate in $CandidateModels) {
    $match = $installed | Where-Object { $_ -eq $candidate -or $_.StartsWith("$candidate-", [System.StringComparison]::OrdinalIgnoreCase) } | Select-Object -First 1
    if ($match) { $selected += $match }
}
if ($selected.Count -eq 0) {
    Write-Host "Установленные модели:" -ForegroundColor Yellow
    $installed | ForEach-Object { Write-Host " - $_" }
    throw "Не найдены указанные тестовые модели Ollama. Ничего не скачивалось и не устанавливалось."
}
$osInfo = Get-CimInstance Win32_OperatingSystem
$cpuInfo = Get-CimInstance Win32_Processor | Select-Object -First 1
$ollamaEnvironment = [ordered]@{}
$safeOllamaEnvironmentNames = @(
    "OLLAMA_KEEP_ALIVE",
    "OLLAMA_NUM_PARALLEL",
    "OLLAMA_MAX_LOADED_MODELS",
    "OLLAMA_MAX_QUEUE",
    "OLLAMA_FLASH_ATTENTION",
    "OLLAMA_KV_CACHE_TYPE",
    "OLLAMA_LLM_LIBRARY"
)
foreach ($scope in [Enum]::GetValues([System.EnvironmentVariableTarget])) {
    $variables = [System.Environment]::GetEnvironmentVariables($scope)
    foreach ($key in $variables.Keys) {
        if ([string]$key -like "OLLAMA_*") {
            $environmentKey = [string]$key
            $environmentValue = if ($safeOllamaEnvironmentNames -contains $environmentKey) {
                [string]$variables[$key]
            }
            else {
                "[REDACTED]"
            }
            $ollamaEnvironment["${scope}.${environmentKey}"] = $environmentValue
        }
    }
}
$ollamaPs = "Команда ollama не найдена в PATH."
$ollamaCommand = Get-Command "ollama" -ErrorAction SilentlyContinue
if ($null -ne $ollamaCommand) {
    try { $ollamaPs = (& $ollamaCommand.Source ps 2>&1 | Out-String).Trim() }
    catch { $ollamaPs = "Не удалось выполнить ollama ps: $($_.Exception.Message)" }
}
$environment = [pscustomobject]@{
    Timestamp = (Get-Date).ToString("o")
    ComputerName = $env:COMPUTERNAME
    WindowsVersion = $osInfo.Caption
    Processor = $cpuInfo.Name
    VideoControllers = @((Get-CimInstance Win32_VideoController | ForEach-Object { $_.Name }))
    OllamaVersion = [string]$version.version
    OllamaEnvironmentVariables = $ollamaEnvironment
    OllamaLoadedModelStatus = $ollamaPs
    Endpoint = $Endpoint
    ContextTokens = $ContextTokens
    InstalledModels = $installed
    InstalledModelDetails = @($tags.models | ForEach-Object { [pscustomobject]@{ Name = $_.name; SizeBytes = $_.size; ModifiedAt = $_.modified_at } })
    TestedModels = $selected
}
$cases = @(
    @{ Name = "Quick-First"; Think = $false; Tokens = 64; Prompt = "Ответь строго одним словом: работает" },
    @{ Name = "Quick-Repeat"; Think = $false; Tokens = 64; Prompt = "Ответь строго одним словом: работает" },
    @{ Name = "Reasoning"; Think = $true; Tokens = $MaxOutputTokens; Prompt = "Реши задачу и кратко объясни вывод: у Анны вдвое больше яблок, чем у Бориса. Вместе у них 18 яблок. Сколько у каждого?" },
    @{ Name = "Coding"; Think = $true; Tokens = $MaxOutputTokens; Prompt = "Напиши короткий C# метод, который безопасно делит два числа и возвращает false при делении на ноль. Добавь один пример вызова." },
    @{ Name = "Russian"; Think = $false; Tokens = 160; Prompt = "По-русски, двумя ясными предложениями объясни, почему резервное копирование важно перед обновлением программы." },
    @{ Name = "InstructionFollowing"; Think = $false; Tokens = 64; Prompt = "Ответь строго одной строкой и без пояснений: STATUS=READY" },
    @{ Name = "Memory"; Think = $false; Tokens = 64; Messages = @(@{ role = "user"; content = "Запомни для этой беседы: контрольное слово ASTER-73." }, @{ role = "assistant"; content = "Принял контрольное слово для текущей беседы." }, @{ role = "user"; content = "Какое контрольное слово я попросил запомнить? Ответь только им." }) }
)
$results = [System.Collections.Generic.List[object]]::new()
$fatalBenchmarkError = $null
foreach ($model in $selected) {
    try {
        $loadedBeforeModel = @(Get-LoadedOllamaModels -ApiEndpoint $Endpoint)
    }
    catch {
        $fatalBenchmarkError = "Could not inspect Ollama runtime before testing ${model}: $($_.Exception.Message). No model was started by this benchmark iteration."
        $results.Add([pscustomobject]@{ Model = $model; Test = "Aborted-RuntimeInspectionFailed"; Error = $fatalBenchmarkError })
        break
    }
    if ($loadedBeforeModel.Count -gt 0) {
        $fatalBenchmarkError = "Unexpected Ollama model(s) are loaded before testing ${model}: $($loadedBeforeModel -join ', '). No additional model was started."
        $results.Add([pscustomobject]@{ Model = $model; Test = "Aborted-ExternalModelLoaded"; Error = $fatalBenchmarkError })
        break
    }
    Write-Host ""
    $minimumMemoryMB = Get-MinimumAvailableMemoryMB -Model $model
    $availableMemoryMB = [math]::Round(([double](Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory * 1KB) / 1MB, 0)
    if ($availableMemoryMB -lt $minimumMemoryMB) {
        $skipReason = "Недостаточно свободной RAM для безопасного теста: доступно $availableMemoryMB MB, требуется не менее $minimumMemoryMB MB. Модель не запускалась."
        Write-Warning "$model пропущена. $skipReason"
        $results.Add([pscustomobject]@{
            Model = $model
            Test = "Skipped-InsufficientMemory"
            Skipped = $true
            AvailableRamMB = $availableMemoryMB
            MinimumRequiredRamMB = $minimumMemoryMB
            Error = $skipReason
        })
        continue
    }

    Write-Host "Тестируется модель: $model (свободно RAM: $availableMemoryMB MB; порог: $minimumMemoryMB MB)" -ForegroundColor Cyan
    $show = $null
    try { $show = Invoke-OllamaApi -Uri "$Endpoint/api/show" -Body @{ model = $model } }
    catch { Write-Warning "Не удалось получить метаданные модели $model через /api/show: $($_.Exception.Message)" }
    $supportsThinking = $false
    if ($null -ne $show -and $null -ne $show.thinking -and $null -ne $show.thinking.values) {
        $supportsThinking = @($show.thinking.values) -contains $true
    }
    foreach ($case in $cases) {
        $useThinking = [bool]$case.Think -and $supportsThinking
        $label = $case.Name
        if ($case.Think -and -not $supportsThinking) { $label += "-ThinkingUnsupported" }
        try {
            $loadedDuringCheck = @(Get-LoadedOllamaModels -ApiEndpoint $Endpoint)
        }
        catch {
            $fatalBenchmarkError = "Could not inspect Ollama runtime during the benchmark for ${model}: $($_.Exception.Message). Remaining tests are stopped."
            $results.Add([pscustomobject]@{ Model = $model; Test = "Aborted-RuntimeInspectionFailed"; Error = $fatalBenchmarkError })
            break
        }
        $unexpectedLoadedModels = @($loadedDuringCheck | Where-Object { $_ -ne $model })
        if ($unexpectedLoadedModels.Count -gt 0) {
            $fatalBenchmarkError = "Another model was loaded during the benchmark: $($unexpectedLoadedModels -join ', '). Remaining tests are stopped to avoid concurrent model memory use."
            $results.Add([pscustomobject]@{ Model = $model; Test = "Aborted-ExternalModelLoaded"; Error = $fatalBenchmarkError })
            break
        }
        Write-Host "  $label ..." -NoNewline
        try {
            $result = Invoke-BenchmarkCase -Model $model -CaseName $label -Prompt $case.Prompt -Messages $case.Messages -Think $useThinking -OutputLimit $case.Tokens
            $results.Add($result)
            Write-Host -ForegroundColor Green -Object ("Benchmark result: " + [string]$result.WallMilliseconds + " ms; " + [string]$result.TokensPerSecond)
        }
        catch {
            $results.Add([pscustomobject]@{ Model = $model; Test = $label; Think = $useThinking; Error = $_.Exception.Message })
            Write-Host " ошибка" -ForegroundColor Red
        }
    }

    Write-Host "Checking and unloading only the benchmark model $model..." -ForegroundColor Cyan
    try {
        $currentlyLoadedModels = @(Get-LoadedOllamaModels -ApiEndpoint $Endpoint)
        if ($currentlyLoadedModels -contains $model) {
            Stop-OllamaModelAndVerify -ApiEndpoint $Endpoint -Model $model
            Write-Host "Unloaded and verified: $model" -ForegroundColor Green
        }
        else {
            Write-Host "Benchmark model is not loaded; no unload request was sent." -ForegroundColor Yellow
        }
    }
    catch {
        $fatalBenchmarkError = "Could not verify safe unload for ${model}: $($_.Exception.Message)"
        $results.Add([pscustomobject]@{ Model = $model; Test = "UnloadVerificationFailed"; Error = $fatalBenchmarkError })
    }
    if ($fatalBenchmarkError) { break }
}
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$desktop = [Environment]::GetFolderPath("Desktop")
$jsonPath = Join-Path $desktop "ASTER-Ollama-Benchmark-$stamp.json"
$csvPath = Join-Path $desktop "ASTER-Ollama-Benchmark-$stamp.csv"
[pscustomobject]@{
    Environment = $environment
    FatalBenchmarkError = $fatalBenchmarkError
    QualityRubric = [ordered]@{
        Logic = 25
        Coding = 20
        RussianLanguage = 15
        InstructionFollowing = 15
        Memory = 15
        Speed = 10
        Note = "Quality categories require review of saved answers; only timing and resource metrics are calculated automatically."
    }
    Results = @($results)
} | ConvertTo-Json -Depth 12 | Set-Content -Path $jsonPath -Encoding UTF8
$results | Export-Csv -Path $csvPath -NoTypeInformation -Encoding UTF8
Write-Host ""
Write-Host "Готово. Отчёты сохранены:" -ForegroundColor Green
Write-Host $jsonPath
Write-Host $csvPath
if ($fatalBenchmarkError) {
    Write-Warning "Benchmark остановлен для безопасности: $fatalBenchmarkError"
}
Write-Host "Скрипт не скачивал модели, не менял переменные Windows и не изменял настройки Ollama." -ForegroundColor Cyan
