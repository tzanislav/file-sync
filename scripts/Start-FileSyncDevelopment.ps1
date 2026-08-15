[CmdletBinding()]
param(
    [switch]$OpenBrowser
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The script is stored in the web repository, while the connector is its sibling repository.
$webRepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$workspaceRoot = (Resolve-Path (Join-Path $webRepositoryRoot '..')).Path
$connectorRepositoryRoot = Join-Path $workspaceRoot 'file-sync-connector'

$backendProject = Join-Path $webRepositoryRoot 'src\FileSync.Web\FileSync.Web.csproj'
$frontendDirectory = Join-Path $webRepositoryRoot 'src\FileSync.Web\ClientApp'
$connectorProject = Join-Path $connectorRepositoryRoot 'src\FileSync.NasAgent\FileSync.NasAgent.csproj'
$logDirectory = Join-Path $PSScriptRoot '.logs'
$standardInputFile = Join-Path $logDirectory 'stdin.eof'
$launchStamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$environmentFile = Join-Path $webRepositoryRoot '.env'

foreach ($requiredPath in @($backendProject, $frontendDirectory, $connectorProject)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required File Sync development path was not found: $requiredPath"
    }
}

$dotnetCommand = (Get-Command 'dotnet' -ErrorAction Stop).Source
$npmCommand = (Get-Command 'npm.cmd' -ErrorAction Stop).Source
New-Item -ItemType Directory -Force -Path $logDirectory | Out-Null

# Keep launched services from inheriting the terminal input handle. Without this,
# an interactive terminal can remain attached until every development service exits.
New-Item -ItemType File -Force -Path $standardInputFile | Out-Null

function Get-ListeningProcessId {
    param(
        [int]$Port
    )

    $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1

    if ($null -eq $listener) {
        return $null
    }

    return [int]$listener.OwningProcess
}

function Import-FileSyncEnvironment {
    param(
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    foreach ($line in Get-Content -LiteralPath $Path) {
        $trimmedLine = $line.Trim()

        if ([string]::IsNullOrWhiteSpace($trimmedLine) -or $trimmedLine.StartsWith('#')) {
            continue
        }

        $separatorIndex = $trimmedLine.IndexOf('=')

        if ($separatorIndex -lt 1) {
            throw "Invalid .env line in $Path. Expected NAME=VALUE."
        }

        $name = $trimmedLine.Substring(0, $separatorIndex).Trim()
        $value = $trimmedLine.Substring($separatorIndex + 1).Trim()

        if (($value.StartsWith('"') -and $value.EndsWith('"')) -or
            ($value.StartsWith("'") -and $value.EndsWith("'"))) {
            $value = $value.Substring(1, $value.Length - 2)
        }

        [Environment]::SetEnvironmentVariable($name, $value, 'Process')
    }

    Write-Host 'Loaded File Sync development environment variable names from .env.'
}

function Start-FileSyncProcess {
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
        return [PSCustomObject]@{
            Service = $Name
            Port = $Port
            ProcessId = $existingProcessId
            Status = 'Already running'
        }
    }

    $standardOutputLog = Join-Path $logDirectory "$launchStamp-$Name.stdout.log"
    $standardErrorLog = Join-Path $logDirectory "$launchStamp-$Name.stderr.log"
    $startProcessParameters = @{
        FilePath = $FilePath
        ArgumentList = $ArgumentLine
        WorkingDirectory = $WorkingDirectory
        WindowStyle = 'Hidden'
        RedirectStandardInput = $standardInputFile
        RedirectStandardOutput = $standardOutputLog
        RedirectStandardError = $standardErrorLog
        PassThru = $true
    }
    $process = Start-Process @startProcessParameters

    Write-Host "$Name started as process $($process.Id). Logs: $standardOutputLog"
    return [PSCustomObject]@{
        Service = $Name
        Port = $Port
        ProcessId = $process.Id
        Status = 'Started'
    }
}

Import-FileSyncEnvironment -Path $environmentFile

$runningServices = @(
    Start-FileSyncProcess -Name 'backend' -Port 5000 -FilePath $dotnetCommand -ArgumentLine "run --project `"$backendProject`"" -WorkingDirectory $webRepositoryRoot
    Start-FileSyncProcess -Name 'frontend' -Port 5173 -FilePath $npmCommand -ArgumentLine 'run dev -- --host localhost --port 5173' -WorkingDirectory $frontendDirectory
    Start-FileSyncProcess -Name 'connector' -Port 5080 -FilePath $dotnetCommand -ArgumentLine "run --project `"$connectorProject`"" -WorkingDirectory $connectorRepositoryRoot
)

Write-Host ''
Write-Host 'Service process IDs:'
$runningServices | Format-Table Service, Port, ProcessId, Status -AutoSize
Write-Host 'Frontend:          http://localhost:5173'
Write-Host 'Web backend:       http://localhost:5000'
Write-Host 'Connector dashboard: http://localhost:5080'
Write-Host "Process logs:      $logDirectory"

if ($OpenBrowser) {
    Start-Process 'http://localhost:5173'
}
