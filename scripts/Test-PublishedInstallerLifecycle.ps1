# Exercise the published package only on an empty GitHub-hosted Windows runner.
# This deliberately never starts Codex-Konten, Codex Desktop, or a router task.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:CODEX_INSTALLER_RUNNER_KIND -ne 'github-hosted' -or
    [string]::IsNullOrWhiteSpace($env:RUNNER_TEMP)) {
    throw 'The installer lifecycle check requires a disposable GitHub-hosted Windows runner.'
}

$app = Join-Path $env:LOCALAPPDATA 'Programs\CodexAccountTray'
$data = Join-Path $env:LOCALAPPDATA 'CodexAccountTray'
$appExe = Join-Path $app 'Codex-Konten.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'CodexAccountTray'
$environmentKey = 'HKCU:\Environment'
$obsoleteBridge = 'CODEX_APP_SERVER_WS_URL'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{52A5EEC2-7834-46B8-9E4B-8AA7648B4D72}_is1'

function Read-Property($Path, $Name) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $key = Get-Item -LiteralPath $Path -ErrorAction Stop
    try {
        return $key.GetValue($Name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    }
    finally {
        $key.Dispose()
    }
}

if ((Test-Path -LiteralPath $app) -or (Test-Path -LiteralPath $data) -or
    (Test-Path -LiteralPath $uninstallKey) -or
    ($null -ne (Read-Property $runKey $runName)) -or
    ($null -ne (Read-Property $environmentKey $obsoleteBridge)) -or
    (Get-Process -Name 'Codex-Konten' -ErrorAction SilentlyContinue)) {
    throw 'A clean test profile is required. No existing files or settings were changed.'
}

$work = Join-Path $env:RUNNER_TEMP ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$marker = Join-Path $data 'fixture-only.txt'
$markerContent = 'Synthetic package lifecycle marker. Not Codex account data.'
$owner = 'https://github.com/Momik-jpg/Codex-Simple-Accounts/releases/download'

function Fetch-PinnedInstaller($Tag, $Digest) {
    $path = Join-Path $work "$Tag-Codex-Konten-Installer.exe"
    Invoke-WebRequest -Uri "$owner/$Tag/Codex-Konten-Installer.exe" -OutFile $path -TimeoutSec 90
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Digest) {
        throw "Published setup hash does not match the pinned $Tag asset; not executing it."
    }
    Write-Host "Verified SHA-256 for $Tag."
    return $path
}

$previous = Fetch-PinnedInstaller 'v1.5.5' 'B37BA984CC360B5B98DD1C99B9AD465A96E471CAACF8DCDA6AE0FE7698B9EAFB'
$current = Fetch-PinnedInstaller 'v1.6.0' '811691AD626E95CF35A363BA9B60A13ACF81F108351A2A6EEBA33D593BEC2FF8'

function Assert-AppNotRunning {
    if (Get-Process -Name 'Codex-Konten' -ErrorAction SilentlyContinue) {
        throw 'The package unexpectedly launched the application.'
    }
}

function Invoke-Package($Path, $Step) {
    $logPath = Join-Path $work "$Step.log"
    $flags = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$logPath`"")
    $process = Start-Process -FilePath $Path -ArgumentList $flags -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        throw "Package step '$Step' returned exit code $($process.ExitCode)."
    }
    Assert-AppNotRunning
}

function Verify-Installed($Version) {
    if (-not (Test-Path -LiteralPath $appExe -PathType Leaf)) { throw 'Installed application file is missing.' }
    if ((Read-Property $uninstallKey 'DisplayVersion') -ne $Version) {
        throw "The registered package version is not $Version."
    }
    $expectedRun = '"' + $appExe + '" --background'
    if ((Read-Property $runKey $runName) -ne $expectedRun) {
        throw 'The expected per-user autostart entry was not installed.'
    }
}

function Assert-Marker {
    if ((Get-Content -LiteralPath $marker -Raw -ErrorAction Stop) -ne $markerContent) {
        throw 'The synthetic data marker did not survive the package step.'
    }
}

function Remove-Package($Step) {
    $uninstall = Join-Path $app 'unins000.exe'
    if (-not (Test-Path -LiteralPath $uninstall -PathType Leaf)) { throw 'Expected uninstaller not found.' }
    Invoke-Package $uninstall $Step
    if ((Test-Path -LiteralPath $appExe) -or (Test-Path -LiteralPath $uninstallKey) -or
        ($null -ne (Read-Property $runKey $runName))) {
        throw 'Uninstall did not remove the application, registration and autostart entry.'
    }
}

Invoke-Package $current 'clean-current'
Verify-Installed '1.6.0'
Write-Host 'Clean v1.6.0 install and per-user autostart passed.'
New-Item -ItemType Directory -Force -Path $data | Out-Null
Set-Content -LiteralPath $marker -Value $markerContent -NoNewline
Remove-Package 'remove-clean-current'
Assert-Marker

Invoke-Package $previous 'install-previous'
Verify-Installed '1.5.5'
Assert-Marker
# Simulate only the old per-user setting that the released installer owns.
New-ItemProperty -LiteralPath $environmentKey -Name $obsoleteBridge -PropertyType String -Value 'ws://127.0.0.1:47831' -Force | Out-Null
Invoke-Package $current 'upgrade-current'
Verify-Installed '1.6.0'
Assert-Marker
if ($null -ne (Read-Property $environmentKey $obsoleteBridge)) {
    throw 'The legacy local bridge value was not removed by upgrade.'
}
Write-Host 'v1.5.5 to v1.6.0 upgrade, separate data preservation and legacy-value cleanup passed.'

Remove-Package 'remove-upgraded'
Assert-Marker
# Neither installer nor uninstaller may remove a value it does not own.
$unrelatedValue = 'fixture-preserve-do-not-connect'
New-ItemProperty -LiteralPath $environmentKey -Name $obsoleteBridge -PropertyType String -Value $unrelatedValue -Force | Out-Null
Invoke-Package $current 'reinstall-current'
Verify-Installed '1.6.0'
Assert-Marker
if ((Read-Property $environmentKey $obsoleteBridge) -ne $unrelatedValue) {
    throw 'Reinstall changed an unrelated per-user environment value.'
}
Remove-Package 'remove-after-reinstall'
Assert-Marker
if ((Read-Property $environmentKey $obsoleteBridge) -ne $unrelatedValue) {
    throw 'Uninstall changed an unrelated per-user environment value.'
}
Remove-ItemProperty -LiteralPath $environmentKey -Name $obsoleteBridge -ErrorAction Stop
Write-Host 'Uninstall and reinstall passed; synthetic data and an unrelated value survived, autostart was removed.'

# No Codex credentials, router execution, or live account switching were tested.
