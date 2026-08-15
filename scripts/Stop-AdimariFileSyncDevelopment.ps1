[CmdletBinding(SupportsShouldProcess)]
param(
    # Allows stopping a listener even when its command line does not match the expected development process.
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Stop-DevelopmentProcess {
    param(
        [string]$Name,
        [int]$Port,
        [string]$ExpectedCommandLinePattern
    )

    $listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1

    if ($null -eq $listener) {
        return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $null; Status = 'Not running' }
    }

    $processId = [int]$listener.OwningProcess
    $processInfo = Get-CimInstance Win32_Process -Filter "ProcessId = $processId" -ErrorAction SilentlyContinue
    $commandLine = ''

    if ($null -ne $processInfo -and $null -ne $processInfo.PSObject.Properties['CommandLine']) {
        $commandLine = [string]$processInfo.CommandLine
    }

    if (-not $Force -and $commandLine -notmatch $ExpectedCommandLinePattern) {
        Write-Warning "$Name was not stopped because process $processId on port $Port does not look like the expected development service. Use -Force only after checking it."
        return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $processId; Status = 'Skipped: unexpected process' }
    }

    if ($PSCmdlet.ShouldProcess("$Name process $processId on port $Port", 'Stop')) {
        Stop-Process -Id $processId
        return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $processId; Status = 'Stopped' }
    }

    return [PSCustomObject]@{ Service = $Name; Port = $Port; ProcessId = $processId; Status = 'WhatIf' }
}

$stoppedServices = @(
    # Windows records a Start-Process Node launch as '"...\node.exe" server.js'.
    Stop-DevelopmentProcess -Name 'adimari-backend' -Port 5001 -ExpectedCommandLinePattern 'node\.exe"?\s+server\.js(?:\s|$)'
    Stop-DevelopmentProcess -Name 'adimari-frontend' -Port 5173 -ExpectedCommandLinePattern 'vite'
    Stop-DevelopmentProcess -Name 'file-sync-backend' -Port 5000 -ExpectedCommandLinePattern 'FileSync\.Web'
    Stop-DevelopmentProcess -Name 'file-sync-diagnostics' -Port 5174 -ExpectedCommandLinePattern 'vite'
    Stop-DevelopmentProcess -Name 'connector' -Port 5080 -ExpectedCommandLinePattern 'FileSync\.NasAgent'
)

Write-Host 'Combined development service stop results:'
$stoppedServices | Format-Table Service, Port, ProcessId, Status -AutoSize
