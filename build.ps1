$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
. (Join-Path $root 'scripts\InstallerOutput.ps1')
$solution = Join-Path $root 'CodexAccountTray.sln'
$project = Join-Path $root 'src\CodexAccountTray\CodexAccountTray.csproj'
$installer = Join-Path $root 'installer\CodexAccountTray.iss'

Assert-CodexInstallerSourceVersion -ProjectPath $project -InstallerScript $installer

dotnet restore $solution
if ($LASTEXITCODE -ne 0) { throw 'Test-Wiederherstellung fehlgeschlagen.' }

dotnet restore $project -r win-x64
if ($LASTEXITCODE -ne 0) { throw 'Publish-Wiederherstellung fehlgeschlagen.' }

dotnet test $solution -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Tests fehlgeschlagen.' }

$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
)
$iscc = $isccCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 wurde nicht gefunden.' }

# Each build packages only what this invocation published, never leftovers
# from the old shared artifacts/publish directory or a neighboring build.
$stagingRoot = Join-Path $root 'artifacts\build-staging'
$null = New-Item -ItemType Directory -Path $stagingRoot -Force
$stage = Join-Path $stagingRoot ([Guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'publish'
$compiled = Join-Path $stage 'installer'
$null = New-Item -ItemType Directory -Path $publish, $compiled -Force
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore `
        -p:PublishSingleFile=true `
        -p:DebugType=None -p:DebugSymbols=false -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'Publish fehlgeschlagen.' }

    & $iscc "/DPublishDirectory=$publish" "/O$compiled" $installer
    if ($LASTEXITCODE -ne 0) { throw 'Installer-Build fehlgeschlagen.' }

    $result = Publish-CodexInstaller -CompiledInstaller (Join-Path $compiled 'Codex-Konten-Installer.exe') `
        -DestinationDirectory (Join-Path $root 'artifacts\installer')
    Write-Output "Installer erstellt: $($result.Path)"
    Write-Output "SHA-256: $($result.Sha256)"
}
finally {
    # Only clean the unique staging directory allocated above.
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
