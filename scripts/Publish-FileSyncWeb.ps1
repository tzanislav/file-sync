[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')]
    [string]$Version = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss'),

    # Production File Sync runs on Ubuntu. Keep this default aligned with the
    # systemd service; use -RuntimeIdentifier win-x64 only for a Windows host.
    [ValidateSet('linux-x64', 'win-x64')]
    [string]$RuntimeIdentifier = 'linux-x64',

    # Production invokes the release through the installed dotnet runtime.
    # Set this only when publishing for a host without that runtime.
    [switch]$SelfContained
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$projectPath = Join-Path $repositoryRoot 'src\FileSync.Web\FileSync.Web.csproj'
$artifactRoot = Join-Path $repositoryRoot 'artifacts'
$outputPath = Join-Path $artifactRoot "FileSync.Web-$Version-$RuntimeIdentifier"
$entryAssembly = Join-Path $outputPath 'FileSync.Web.dll'
$localConfiguration = Join-Path $outputPath 'appsettings.Local.json'
$templateConfiguration = Join-Path $outputPath 'appsettings.Local.example.json'
$manifestPath = Join-Path $outputPath 'release-manifest.json'

if (Test-Path -LiteralPath $outputPath) {
    throw "Release output already exists: $outputPath. Choose a new -Version rather than replacing an existing artifact."
}

New-Item -ItemType Directory -Force -Path $artifactRoot | Out-Null
$selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }

& dotnet publish $projectPath `
    -c Release `
    -r $RuntimeIdentifier `
    --self-contained $selfContainedValue `
    -p:PublishTrimmed=false `
    -o $outputPath

if ($LASTEXITCODE -ne 0) {
    throw "File Sync web publish failed with exit code $LASTEXITCODE."
}

if (-not (Test-Path -LiteralPath $entryAssembly)) {
    throw "File Sync web publish did not produce the expected entry assembly: $entryAssembly"
}

if (Test-Path -LiteralPath $localConfiguration) {
    throw "Release safety check failed: machine-local configuration was included in the package."
}

if (-not (Test-Path -LiteralPath $templateConfiguration)) {
    throw "Release safety check failed: the safe local configuration template was not included."
}

$assemblyHash = (Get-FileHash -LiteralPath $entryAssembly -Algorithm SHA256).Hash
$manifest = [ordered]@{
    schemaVersion = 1
    product = 'FileSync Web Coordinator'
    version = $Version
    publishedAtUtc = (Get-Date).ToUniversalTime().ToString('O')
    runtimeIdentifier = $RuntimeIdentifier
    selfContained = [bool]$SelfContained
    protocol = 'browser-upload-s3-v1'
    entryAssembly = 'FileSync.Web.dll'
    entryAssemblySha256 = $assemblyHash
    localConfiguration = [ordered]@{
        included = $false
        template = 'appsettings.Local.example.json'
        targetFile = 'appsettings.Local.json'
        requiredEnvironmentVariables = @(
            'FIREBASE_PROJECT_ID',
            'NAS_EXPLORER_CONNECTOR_KEY'
        )
    }
}

$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding utf8

Write-Host "File Sync web release created: $outputPath"
Write-Host "Manifest: $manifestPath"
Write-Host "Copy appsettings.Local.example.json to appsettings.Local.json on the target host and fill its S3 settings (or leave S3 values null to use NAS_EXPLORER_* environment values). Configure FIREBASE_PROJECT_ID and NAS_EXPLORER_CONNECTOR_KEY as environment variables."
