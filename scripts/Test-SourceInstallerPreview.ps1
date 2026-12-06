# Never run this installation check in a developer's Windows profile.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:CODEX_INSTALLER_RUNNER_KIND -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'Momik-jpg/Codex-Simple-Accounts' -or
    $env:GITHUB_REF -ne 'refs/heads/qa/review-installer-8-11' -or
    [string]::IsNullOrWhiteSpace($env:RUNNER_TEMP)) {
    throw 'This test only runs on a disposable runner on the source-installer QA branch.'
}

$root = Split-Path -Parent $PSScriptRoot
$installer = Join-Path $root 'artifacts\installer\Codex-Konten-Installer.exe'
$app = Join-Path $env:LOCALAPPDATA 'Programs\CodexAccountTray'
$data = Join-Path $env:LOCALAPPDATA 'CodexAccountTray'
$appExe = Join-Path $app 'Codex-Konten.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'CodexAccountTray'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{52A5EEC2-7834-46B8-9E4B-8AA7648B4D72}_is1'
$bridgeKey = 'HKCU:\Environment'
$bridgeName = 'CODEX_APP_SERVER_WS_URL'

function Read-Value($Key, $Name) {
    if (-not (Test-Path -LiteralPath $Key)) { return $null }
    $registry = Get-Item -LiteralPath $Key
    try { return $registry.GetValue($Name, $null) }
    finally { $registry.Dispose() }
}

function Assert-AppNotRunning {
    if (Get-Process -Name 'Codex-Konten' -ErrorAction SilentlyContinue) {
        throw 'Quiet installation unexpectedly opened Codex-Konten.'
    }
}

Assert-AppNotRunning
if ((Test-Path -LiteralPath $app) -or (Test-Path -LiteralPath $data) -or
    (Test-Path -LiteralPath $uninstallKey) -or
    ($null -ne (Read-Value $runKey $runName)) -or
    ($null -ne (Read-Value $bridgeKey $bridgeName))) {
    throw 'A clean profile is required; no files or settings were changed.'
}

function Invoke-Setup($File, $Phase) {
    if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "Missing file during ${Phase}." }
    $log = Join-Path $env:RUNNER_TEMP "source-preview-$Phase.log"
    $flags = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"")
    $process = Start-Process -FilePath $File -ArgumentList $flags -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Step $Phase failed with code $($process.ExitCode)." }
    Assert-AppNotRunning
}

. (Join-Path $root 'scripts\InstallerOutput.ps1')
Assert-CodexInstallerHeader -Path $installer
Assert-CodexInstallerPayload -Path $installer
$installerHash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash
Write-Host "Source installer SHA-256: $installerHash"

[xml]$project = Get-Content -LiteralPath (Join-Path $root 'src\CodexAccountTray\CodexAccountTray.csproj') -Raw
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'The project must state its source version.' }

Invoke-Setup $installer 'install'
if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) { throw 'Installed application is missing.' }
if ((Read-Value $uninstallKey 'DisplayVersion') -ne $version -or
    (Get-Item -LiteralPath $appExe).VersionInfo.FileVersion -ne "$version.0") {
    throw 'Installed binary or registration does not match the declared source version.'
}
if ((Read-Value $runKey $runName) -ne ('"' + $appExe + '" --background')) {
    throw 'Unexpected per-user autostart registration.'
}

$relativeFiles = @('desktop_entry.py', 'router.py', 'routing_policy.json',
    'assessment.schema.json', 'prompts\triage.txt', 'task-router\SKILL.md')
foreach ($relative in $relativeFiles) {
    $source = Join-Path (Join-Path $root 'tools\task-router') $relative
    $installed = Join-Path (Join-Path $app 'TaskRouter') $relative
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash) {
        throw "Installed router content differs from the source: $relative"
    }
}
Write-Host "Installed source version $version, checked six byte-identical router assets, and did not run the application."

New-Item -ItemType Directory -Path $data -Force | Out-Null
$marker = Join-Path $data 'fixture-only.txt'
Set-Content -LiteralPath $marker -Value 'synthetic fixture only' -NoNewline
Invoke-Setup (Join-Path $app 'unins000.exe') 'uninstall'
if ((Test-Path -LiteralPath $appExe) -or (Test-Path -LiteralPath $uninstallKey) -or
    ($null -ne (Read-Value $runKey $runName)) -or
    (Get-Content -LiteralPath $marker -Raw) -ne 'synthetic fixture only') {
    throw 'Uninstall did not clean its registration or preserve the synthetic marker.'
}
Write-Host 'Source package uninstall removed the app and autostart, and preserved the synthetic marker.'
