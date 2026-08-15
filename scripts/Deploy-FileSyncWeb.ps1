[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateScript({ Test-Path -LiteralPath $_ -PathType Container })]
    [string]$ReleaseDirectory,

    [string]$RemoteHost = 'ec2-54-76-118-84.eu-west-1.compute.amazonaws.com',

    [string]$RemoteUser = 'ubuntu',

    [string]$RemoteDirectory = '/home/ubuntu/file-sync',

    [string]$KeyPath = 'D:\Libraries\Work\Dev\Web Development\adimari-key-pair.pem',

    [string]$PublicHost = 'adimari-db.com'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-Value {
    param(
        [Parameter(Mandatory)][bool]$Condition,
        [Parameter(Mandatory)][string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Invoke-NativeCommand {
    param(
        [Parameter(Mandatory)][string]$Command,
        [Parameter(ValueFromRemainingArguments)][string[]]$Arguments
    )

    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Command failed with exit code ${LASTEXITCODE}: $Command $($Arguments -join ' ')"
    }
}

Assert-Value ($RemoteHost -match '^[A-Za-z0-9.-]+$') 'RemoteHost contains unsupported characters.'
Assert-Value ($RemoteUser -match '^[A-Za-z0-9_-]+$') 'RemoteUser contains unsupported characters.'
Assert-Value ($RemoteDirectory -match '^/[A-Za-z0-9._/-]+$') 'RemoteDirectory must be an absolute Unix path without spaces.'
Assert-Value ([string]::IsNullOrWhiteSpace($PublicHost) -or $PublicHost -match '^[A-Za-z0-9.-]+$') 'PublicHost contains unsupported characters.'
Assert-Value (Test-Path -LiteralPath $KeyPath -PathType Leaf) "SSH key was not found: $KeyPath"

$releasePath = (Resolve-Path -LiteralPath $ReleaseDirectory).Path
$manifestPath = Join-Path $releasePath 'release-manifest.json'
$assemblyPath = Join-Path $releasePath 'FileSync.Web.dll'
$localConfigurationPath = Join-Path $releasePath 'appsettings.Local.json'

Assert-Value (Test-Path -LiteralPath $manifestPath -PathType Leaf) "Release manifest was not found: $manifestPath"
Assert-Value (Test-Path -LiteralPath $assemblyPath -PathType Leaf) "Release assembly was not found: $assemblyPath"
Assert-Value (-not (Test-Path -LiteralPath $localConfigurationPath -PathType Leaf)) 'Refusing to deploy a release that contains appsettings.Local.json.'

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
Assert-Value ($manifest.product -eq 'FileSync Web Coordinator') 'Release manifest is not a File Sync coordinator package.'
Assert-Value ($manifest.protocol -eq 'browser-upload-s3-v1') 'Release does not contain the verified browser-upload S3 protocol.'
Assert-Value ($manifest.runtimeIdentifier -eq 'linux-x64') 'Production requires a linux-x64 coordinator release.'
Assert-Value ($manifest.version -match '^[A-Za-z0-9][A-Za-z0-9._-]*$') 'Release manifest has an invalid version.'

$assemblyHash = (Get-FileHash -LiteralPath $assemblyPath -Algorithm SHA256).Hash.ToLowerInvariant()
Assert-Value ($assemblyHash -eq ([string]$manifest.entryAssemblySha256).ToLowerInvariant()) 'Release assembly hash does not match its manifest.'

$tarExecutable = (Get-Command tar.exe -CommandType Application -ErrorAction Stop).Source
$scpExecutable = (Get-Command scp.exe -CommandType Application -ErrorAction Stop).Source
$sshExecutable = (Get-Command ssh.exe -CommandType Application -ErrorAction Stop).Source
$archivePath = Join-Path (Split-Path -Parent $releasePath) "FileSync.Web-$($manifest.version)-linux-x64.tar.gz"
$remoteArchive = "/tmp/FileSync.Web-$($manifest.version)-linux-x64.tar.gz"

if (-not (Test-Path -LiteralPath $archivePath -PathType Leaf)) {
    Invoke-NativeCommand $tarExecutable '-czf' $archivePath '-C' $releasePath '.'
}

$archiveHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$publicHealthCheck = if ([string]::IsNullOrWhiteSpace($PublicHost)) { 'false' } else { 'true' }
$remoteScript = @'
set -euo pipefail

base=__REMOTE_DIRECTORY__
release_id=__RELEASE_ID__
release_dir="$base/releases/$release_id"
archive=__REMOTE_ARCHIVE__
expected_assembly_hash=__ASSEMBLY_HASH__
expected_archive_hash=__ARCHIVE_HASH__
check_public=__CHECK_PUBLIC__
public_host=__PUBLIC_HOST__
old_release="$(readlink -f "$base/current")"

rollback() {
    printf '%s\n' "Deployment failed; restoring $old_release" >&2
    ln -s "$old_release" "$base/current.rollback"
    mv -Tf "$base/current.rollback" "$base/current"
    sudo systemctl restart file-sync.service
}

wait_for_status() {
    url="$1"
    expected_status="$2"

    for attempt in $(seq 1 30); do
        status="$(curl --silent --output /dev/null --write-out '%{http_code}' "$url" || true)"
        if [ "$status" = "$expected_status" ]; then
            return 0
        fi

        sleep 1
    done

    return 1
}

test -d "$old_release"
test ! -e "$release_dir"
test -f "$archive"
test "$(sha256sum "$archive" | awk '{print $1}')" = "$expected_archive_hash"

mkdir -p "$release_dir"
tar -xzf "$archive" -C "$release_dir"
test -f "$release_dir/FileSync.Web.dll"
test ! -f "$release_dir/appsettings.Local.json"
test "$(sha256sum "$release_dir/FileSync.Web.dll" | awk '{print $1}')" = "$expected_assembly_hash"

ln -s "$release_dir" "$base/current.next"
mv -Tf "$base/current.next" "$base/current"

if ! sudo systemctl restart file-sync.service; then
    rollback
    exit 1
fi

if ! sudo systemctl is-active --quiet file-sync.service; then
    rollback
    exit 1
fi

if ! wait_for_status 'http://127.0.0.1:5002/api/storage-nodes' '401'; then
    rollback
    exit 1
fi

if [ "$check_public" = 'true' ]; then
    if ! wait_for_status "https://$public_host/file-sync-api/api/storage-nodes" '401'; then
        rollback
        exit 1
    fi
fi

printf '%s\n' "File Sync coordinator release $release_id is active. Previous release: $old_release"
'@

$remoteScript = $remoteScript.Replace('__REMOTE_DIRECTORY__', $RemoteDirectory)
$remoteScript = $remoteScript.Replace('__RELEASE_ID__', [string]$manifest.version)
$remoteScript = $remoteScript.Replace('__REMOTE_ARCHIVE__', $remoteArchive)
$remoteScript = $remoteScript.Replace('__ASSEMBLY_HASH__', $assemblyHash)
$remoteScript = $remoteScript.Replace('__ARCHIVE_HASH__', $archiveHash)
$remoteScript = $remoteScript.Replace('__CHECK_PUBLIC__', $publicHealthCheck)
$remoteScript = $remoteScript.Replace('__PUBLIC_HOST__', $PublicHost)
$remotePayload = [Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($remoteScript))
$remoteCommand = "printf %s '$remotePayload' | base64 --decode | bash"

if ($PSCmdlet.ShouldProcess("$RemoteUser@$RemoteHost", "Deploy File Sync coordinator $($manifest.version)")) {
    Invoke-NativeCommand $scpExecutable '-i' $KeyPath '-o' 'BatchMode=yes' $archivePath "${RemoteUser}@${RemoteHost}:$remoteArchive"
    Invoke-NativeCommand $sshExecutable '-i' $KeyPath '-o' 'BatchMode=yes' '-o' 'ConnectTimeout=20' "${RemoteUser}@${RemoteHost}" $remoteCommand
}
