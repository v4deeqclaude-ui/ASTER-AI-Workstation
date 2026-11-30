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

Write-Host "ASTER - Safe Ollama local model downloader" -ForegroundColor Cyan
Write-Host "Only missing models will be downloaded. Models will not be run and settings will not be changed."
Write-Host "Endpoint: $Endpoint"

$ollama = Get-Command "ollama" -ErrorAction SilentlyContinue
if ($null -eq $ollama) {
    throw "Ollama command was not found in PATH. Install Ollama from https://ollama.com/download and retry."
}

$versionOutput = (& $ollama.Source --version 2>&1 | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Could not determine Ollama version: $versionOutput"
}
Write-Host "Ollama: $versionOutput"

# Read-only resource snapshot. RAM is reported for later inference planning;
# model downloads are gated by disk space, not by currently free RAM.
$os = Get-CimInstance Win32_OperatingSystem
$totalRamGB = [math]::Round(([double]$os.TotalVisibleMemorySize * 1KB / 1GB), 2)
$freeRamGB = [math]::Round(([double]$os.FreePhysicalMemory * 1KB / 1GB), 2)
Write-Host "Total RAM: $totalRamGB GB"
Write-Host "Currently free RAM: $freeRamGB GB"
if ($freeRamGB -lt 6.5) {
    Write-Host "WARNING: less than 6.5 GB RAM is free. Downloads are allowed, but do not run or test 4B models yet." -ForegroundColor Yellow
}
else {
    Write-Host "Free RAM is sufficient to consider a separate controlled 4B test after download." -ForegroundColor Green
}

try {
    $apiVersion = Invoke-RestMethod -Uri "$Endpoint/api/version" -TimeoutSec 10
    $installed = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    Write-Host "Already installed models: $($installed -join ", ")"
    try {
        $running = Invoke-RestMethod -Uri "$Endpoint/api/ps" -TimeoutSec 10
        $runningNames = @($running.models | ForEach-Object { [string]$_.name })
        if ($runningNames.Count -eq 0) {
            Write-Host "No Ollama models are currently loaded in RAM."
        }
        else {
            Write-Host "Currently active Ollama models: $($runningNames -join ', ')"
        }
    }
    catch {
        Write-Host "Could not retrieve active models from /api/ps: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}
catch {
    throw "Ollama API is unavailable at $Endpoint. The script will not start Ollama automatically or change anything. Details: $($_.Exception.Message)"
}

$modelStore = Get-OllamaModelStorePath
if (-not [System.IO.Path]::IsPathRooted($modelStore)) {
    throw "Model store path is not absolute: $modelStore. Check OLLAMA_MODELS manually."
}

$driveRoot = [System.IO.Path]::GetPathRoot($modelStore)
if ([string]::IsNullOrWhiteSpace($driveRoot)) {
    throw "Could not determine the model storage drive: $modelStore"
}
$deviceId = $driveRoot.TrimEnd("\")
$disk = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='$deviceId'"
if ($null -eq $disk) {
    throw "Could not check free space on drive $deviceId."
}

$freeDiskGB = [math]::Round(([double]$disk.FreeSpace / 1GB), 2)
Write-Host "Model store: $modelStore"
Write-Host "Free space on drive $deviceId : $freeDiskGB GB"

if ($freeDiskGB -lt $MinimumFreeDiskGB) {
    throw "Not enough free disk space. Minimum required: $MinimumFreeDiskGB GB. No models were downloaded."
}

$allowedModels = @("qwen3.5:4b", "gemma3:4b")
foreach ($model in $Models) {
    if ($allowedModels -notcontains $model) {
        throw " '$model' is not in this script approved list. Allowed: $($allowedModels -join ', ')."
    }
}

foreach ($model in $Models) {
    $currentInstalled = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    if ($currentInstalled -contains $model) {
        Write-Host "Already installed: $model  skipping." -ForegroundColor Yellow
        continue
    }

    Write-Host ""
    Write-Host "Downloading $model. Other models will not be started." -ForegroundColor Cyan
    & $ollama.Source pull $model
    if ($LASTEXITCODE -ne 0) {
        throw "Download of $model failed with exit code $LASTEXITCODE. No following models were downloaded."
    }

    $verified = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
    if ($verified -notcontains $model) {
        throw "Ollama completed pull, but model $model did not appear in /api/tags. Check the model list manually."
    }

    Write-Host "Installation verified: $model" -ForegroundColor Green
}

$finalModels = @(Get-InstalledModelNames -ApiEndpoint $Endpoint)
Write-Host ""
Write-Host "Check completed. Target model status:" -ForegroundColor Green
foreach ($model in $Models) {
    if ($finalModels -contains $model) {
        Write-Host "  INSTALLED  $model"
    }
    else {
        Write-Host "  MISSING    $model" -ForegroundColor Yellow
    }
}

Write-Host ""
Write-Host "IMPORTANT: this script only downloads models. It does not load them into RAM, run inference, remove existing models, update Ollama, or change Windows settings."
Write-Host "Before testing each 4B model, re-check free RAM separately. Do not run both models simultaneously."
