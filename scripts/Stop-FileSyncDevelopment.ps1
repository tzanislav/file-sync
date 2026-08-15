[CmdletBinding(SupportsShouldProcess)]
param(
    # Allows stopping a process on a File Sync port even when its command line does not match the expected service.
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Stop-FileSyncProcess {
    param(
        [string]$Name,
        [int]$Port,
        [string]$ExpectedCommandLinePattern
    )

    $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1

    if ($null -eq $listener) {
        return [PSCustomObject]@{
            Service = $Name
            Port = $Port
            ProcessId = $null
            Status = 'Not running'
        }
    }

    $processId = [int]$listener.OwningProcess
    $processInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $processId"
    $commandLine = $processInfo.CommandLine

    if ($null -eq $commandLine) {
        $commandLine = ''
    }

    if (-not $Force -and $commandLine -notmatch $ExpectedCommandLinePattern) {
        Write-Warning "$Name was not stopped because process $processId on port $Port does not look like the expected File Sync process. Use -Force only after checking it."
        return [PSCustomObject]@{
            Service = $Name
            Port = $Port
            ProcessId = $processId
            Status = 'Skipped: unexpected process'
        }
    }

    if ($PSCmdlet.ShouldProcess("$Name process $processId on port $Port", 'Stop')) {
        Stop-Process -Id $processId
        return [PSCustomObject]@{
            Service = $Name
            Port = $Port
            ProcessId = $processId
            Status = 'Stopped'
        }
    }

    return [PSCustomObject]@{
        Service = $Name
        Port = $Port
        ProcessId = $processId
        Status = 'WhatIf'
    }
}

$stoppedServices = @(
    Stop-FileSyncProcess -Name 'backend' -Port 5000 -ExpectedCommandLinePattern 'FileSync\.Web'
    Stop-FileSyncProcess -Name 'frontend' -Port 5173 -ExpectedCommandLinePattern 'vite'
    Stop-FileSyncProcess -Name 'connector' -Port 5080 -ExpectedCommandLinePattern 'FileSync\.NasAgent'
)

Write-Host 'Service stop results:'
$stoppedServices | Format-Table Service, Port, ProcessId, Status -AutoSize
