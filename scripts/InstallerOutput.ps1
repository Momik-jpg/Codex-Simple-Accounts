function Publish-CodexInstaller {
    param(
        [Parameter(Mandatory)][string] $CompiledInstaller,
        [Parameter(Mandatory)][string] $DestinationDirectory
    )

    if (-not [System.IO.File]::Exists($CompiledInstaller) -or
        (Get-Item -LiteralPath $CompiledInstaller -ErrorAction Stop).Length -eq 0) {
        throw 'Im aktuellen Build wurde kein Installer erstellt.'
    }

    $null = New-Item -ItemType Directory -Path $DestinationDirectory -Force
    $destination = Join-Path $DestinationDirectory 'Codex-Konten-Installer.exe'
    if ([System.IO.File]::Exists($destination)) {
        # Both files are staged beneath artifacts on the same volume.
        # Keep the previous file in the current staging directory until cleanup.
        $previous = Join-Path (Split-Path -Parent $CompiledInstaller) 'previous-installer.exe'
        [System.IO.File]::Replace($CompiledInstaller, $destination, $previous)
    }
    else {
        [System.IO.File]::Move($CompiledInstaller, $destination)
    }

    return $destination
}
