[CmdletBinding()]
param(
    [switch]$OpenBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The combined development environment keeps each application independent while
# starting them from one command. Adimari owns port 5173; File Sync diagnostics
# use 5174 to avoid a Vite port collision.
$fileSyncRepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$workspaceRoot = (Resolve-Path (Join-Path $fileSyncRepositoryRoot '..')).Path
$connectorRepositoryRoot = Join-Path $workspaceRoot 'file-sync-connector'
$adimariRepositoryRoot = Join-Path $workspaceRoot 'adimari-project'

$fileSyncBackendProject = Join-Path $fileSyncRepositoryRoot 'src\FileSync.Web\FileSync.Web.csproj'
$fileSyncFrontendDirectory = Join-Path $fileSyncRepositoryRoot 'src\FileSync.Web\ClientApp'
$connectorProject = Join-Path $connectorRepositoryRoot 'src\FileSync.NasAgent\FileSync.NasAgent.csproj'
$adimariBackendDirectory = Join-Path $adimariRepositoryRoot 'Backend'
$adimariBackendEntryPoint = Join-Path $adimariBackendDirectory 'server.js'
$adimariFrontendDirectory = Join-Path $adimariRepositoryRoot 'front-end'
$fileSyncEnvironmentFile = Join-Path $fileSyncRepositoryRoot '.env'
$logDirectory = Join-Path $PSScriptRoot '.logs'
$standardInputFile = Join-Path $logDirectory 'stdin.eof'
$launchStamp = Get-Date -Format 'yyyyMMdd-HHmmss'

foreach ($requiredPath in @(
    $fileSyncBackendProject,
    $fileSyncFrontendDirectory,
    $connectorProject,
    $adimariBackendEntryPoint,
    $adimariFrontendDirectory
)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required combined-development path was not found: $requiredPath"
    }
}

$dotnetCommand = (Get-Command 'dotnet' -ErrorAction Stop).Source
$nodeCommand = (Get-Command 'node' -ErrorAction Stop).Source
$npmCommand = (Get-Command 'npm.cmd' -ErrorAction Stop).Source
New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null
New-Item -ItemType File -Force -Path $standardInputFile | Out-Null

function Get-ListeningProcessId {
    param([int]$Port)

    $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1

    if ($null -eq $listener) {
        return $null
    }

    return [int]$listener.OwningProcess
}

function Start-DevelopmentProcess {
    param(
        [string]$Name,
        [int]$Port,
        [string]$FilePath,
        [string]$ArgumentLine,
        [string]$WorkingDirectory
    )

    $existingProcessId = Get-ListeningProcessId -Port $Port

    if ($null -ne $existingProcessId) {
        Write-Host "$Name was not started because port $Port is already listening (process $existingProcessId)."
        return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $existingProcessId; Status = 'Already running' }
    }

    $standardOutputLog = Join-Path $logDirectory "$launchStamp-$Name.stdout.log"
    $standardErrorLog = Join-Path $logDirectory "$launchStamp-$Name.stderr.log"
    $process = Start-Process -FilePath $FilePath -ArgumentList $ArgumentLine -WorkingDirectory $WorkingDirectory `
        -WindowStyle Hidden -RedirectStandardInput $standardInputFile -RedirectStandardOutput $standardOutputLog `
        -RedirectStandardError $standardErrorLog -PassThru

    Write-Host "$Name started as process $($process.Id). Logs: $standardOutputLog"
    return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $process.Id; Status = 'Started' }
}

function Import-FileSyncEnvironment {
    if (-not (Test-Path -LiteralPath $fileSyncEnvironmentFile)) {
        return
    }

    foreach ($line in Get-Content -LiteralPath $fileSyncEnvironmentFile) {
        $trimmedLine = $line.Trim()

        if ([string]::IsNullOrWhiteSpace($trimmedLine) -or $trimmedLine.StartsWith('#')) {
            continue
        }

        $separatorIndex = $trimmedLine.IndexOf('=')

        if ($separatorIndex -lt 1) {
            throw "Invalid .env line in $fileSyncEnvironmentFile. Expected NAME=VALUE."
        }

        $name = $trimmedLine.Substring(0, $separatorIndex).Trim()
        $value = $trimmedLine.Substring($separatorIndex + 1).Trim()

        if (($value.StartsWith('"') -and $value.EndsWith('"')) -or
            ($value.StartsWith("'") -and $value.EndsWith("'"))) {
            $value = $value.Substring(1, $value.Length - 2)
        }

        [Environment]::SetEnvironmentVariable($name, $value, 'Process')
    }

    Write-Host 'Loaded File Sync development environment from .env.'
}

function Remove-LegacyFileServerEnvironment {
    # Older File Sync .env files used FILE_SERVER_* names. dotenv does not
    # overwrite inherited values, so a long-lived VS Code PowerShell session
    # could make Adimari's File Server use File Sync's files-sync/ prefix
    # instead of its own Backend/.env files/ prefix.
    foreach ($name in @(
        'FILE_SERVER_AWS_ACCESS_KEY_ID',
        'FILE_SERVER_AWS_SECRET_ACCESS_KEY',
        'FILE_SERVER_AWS_REGION',
        'FILE_SERVER_AWS_BUCKET',
        'FILE_SERVER_S3_PREFIX',
        'FILE_SERVER_PUBLIC_BASE_URL',
        'FILE_SERVER_DEV_BASE_URL',
        'FILE_SERVER_CONNECTOR_KEY'
    )) {
        [Environment]::SetEnvironmentVariable($name, $null, 'Process')
    }
}

# Start Adimari before importing File Sync variables. Its backend loads its own
# Backend/.env with dotenv and must not inherit File Sync's similarly named S3 settings.
Remove-LegacyFileServerEnvironment
$runningServices = @(
    Start-DevelopmentProcess -Name 'adimari-backend' -Port 5001 -FilePath $nodeCommand -ArgumentLine 'server.js' -WorkingDirectory $adimariBackendDirectory
    Start-DevelopmentProcess -Name 'adimari-frontend' -Port 5173 -FilePath $npmCommand -ArgumentLine 'run dev -- --host localhost --port 5173' -WorkingDirectory $adimariFrontendDirectory
)

Import-FileSyncEnvironment

$runningServices += @(
    Start-DevelopmentProcess -Name 'file-sync-backend' -Port 5000 -FilePath $dotnetCommand -ArgumentLine "run --project `"$fileSyncBackendProject`"" -WorkingDirectory $fileSyncRepositoryRoot
    Start-DevelopmentProcess -Name 'file-sync-diagnostics' -Port 5174 -FilePath $npmCommand -ArgumentLine 'run dev -- --host localhost --port 5174' -WorkingDirectory $fileSyncFrontendDirectory
    Start-DevelopmentProcess -Name 'connector' -Port 5080 -FilePath $dotnetCommand -ArgumentLine "run --project `"$connectorProject`"" -WorkingDirectory $connectorRepositoryRoot
)

Write-Host ''
Write-Host 'Combined development service process IDs:'
$runningServices | Format-Table Service, Port, ProcessId, Status -AutoSize
Write-Host 'Adimari:                   http://localhost:5173'
Write-Host 'Adimari backend:           http://localhost:5001'
Write-Host 'File Sync diagnostics:     http://localhost:5174'
Write-Host 'File Sync API:             http://localhost:5000'
Write-Host 'Connector dashboard:       http://localhost:5080'
Write-Host "Process logs:              $logDirectory"

if ($OpenBrowser) {
    Start-Process 'http://localhost:5173'
}
