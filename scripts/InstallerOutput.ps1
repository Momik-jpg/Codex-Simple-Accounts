function Assert-CodexInstallerSourceVersion {
    param(
        [Parameter(Mandatory)][string] $ProjectPath,
        [Parameter(Mandatory)][string] $InstallerScript
    )

    [xml]$project = Get-Content -LiteralPath $ProjectPath -Raw
    $versions = @($project.SelectNodes('/Project/PropertyGroup/Version'))
    $fileVersions = @($project.SelectNodes('/Project/PropertyGroup/FileVersion'))
    if ($versions.Count -ne 1 -or $fileVersions.Count -ne 1) {
        throw 'Version und FileVersion müssen im Projekt jeweils einmal angegeben sein.'
    }

    $source = Get-Content -LiteralPath $InstallerScript -Raw
    $expected = @(
        @{ Name = 'AppVersion'; Pattern = '(?m)^[ \t]*#define[ \t]+AppVersion[ \t]+"([^"\r\n]+)"[ \t]*\r?$'; Value = $versions[0].InnerText.Trim() }
        @{ Name = 'VersionInfoProductVersion'; Pattern = '(?m)^[ \t]*VersionInfoProductVersion[ \t]*=([^\r\n]+)\r?$'; Value = $versions[0].InnerText.Trim() }
        @{ Name = 'VersionInfoVersion'; Pattern = '(?m)^[ \t]*VersionInfoVersion[ \t]*=([^\r\n]+)\r?$'; Value = $fileVersions[0].InnerText.Trim() }
    )
    foreach ($entry in $expected) {
        $found = [regex]::Matches($source, $entry.Pattern)
        if ([string]::IsNullOrWhiteSpace($entry.Value) -or $found.Count -ne 1 -or
            $found[0].Groups[1].Value.Trim() -cne $entry.Value) {
            throw "Installer-Version $($entry.Name) stimmt nicht mit dem Projekt überein."
        }
    }
}

function Assert-CodexInstallerHeader {
    param([Parameter(Mandatory)][string] $Path)

    # A basic PE structure sanity check, not Windows validation or signing.
    $reader = [System.IO.BinaryReader]::new([System.IO.File]::OpenRead($Path))
    try {
        if ($reader.BaseStream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5a4d) {
            throw 'Der kompilierte Installer hat keinen gültigen PE-Kopf.'
        }
        $reader.BaseStream.Position = 0x3c
        $signatureOffset = $reader.ReadUInt32()
        $optionalHeaderOffset = [long] $signatureOffset + 24 # signature + COFF header
        if ($signatureOffset -lt 64 -or $optionalHeaderOffset -gt $reader.BaseStream.Length) {
            throw 'Der kompilierte Installer hat keinen gültigen PE-Kopf.'
        }
        $reader.BaseStream.Position = $signatureOffset
        if ($reader.ReadUInt32() -ne 0x00004550) {
            throw 'Der kompilierte Installer hat keinen gültigen PE-Kopf.'
        }
        $reader.BaseStream.Position = [long] $signatureOffset + 6
        $numberOfSections = $reader.ReadUInt16()
        $reader.BaseStream.Position = [long] $signatureOffset + 20
        $optionalHeaderSize = $reader.ReadUInt16()
        $sectionTableEnd = $optionalHeaderOffset + $optionalHeaderSize + [long] $numberOfSections * 40
        if ($optionalHeaderSize -lt 2 -or $numberOfSections -eq 0 -or $sectionTableEnd -gt $reader.BaseStream.Length) {
            throw 'Der kompilierte Installer hat einen unvollständigen PE-Kopf.'
        }
        $reader.BaseStream.Position = $optionalHeaderOffset
        if ($reader.ReadUInt16() -notin @(0x010b, 0x020b)) {
            throw 'Der kompilierte Installer hat keinen gültigen PE-Kopf.'
        }

        # Section records use file offsets, not virtual addresses.
        $sectionTableStart = $optionalHeaderOffset + $optionalHeaderSize
        for ($index = 0; $index -lt $numberOfSections; $index++) {
            $reader.BaseStream.Position = $sectionTableStart + [long] $index * 40 + 16
            $rawSize = [long] $reader.ReadUInt32()
            $rawOffset = [long] $reader.ReadUInt32()
            if ($rawSize -ne 0 -and
                ($rawOffset -lt $sectionTableEnd -or $rawOffset + $rawSize -gt $reader.BaseStream.Length)) {
                throw 'Der kompilierte Installer hat einen PE-Kopf mit unvollständigen Abschnittsdaten.'
            }
        }
    }
    finally {
        $reader.Dispose()
    }
}

function Assert-CodexInstallerPayload {
    param([Parameter(Mandatory)][string] $Path)

    if (-not ('CodexInstallerPayload' -as [type])) {
        $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'InstallerPayload.cs') -Raw -ErrorAction Stop
        Add-Type -TypeDefinition $source -ErrorAction Stop
    }
    $minimumLength = [CodexInstallerPayload]::ReadDeclaredLength($Path)
    if ((Get-Item -LiteralPath $Path -ErrorAction Stop).Length -lt $minimumLength) {
        throw 'Der kompilierte Installer enthält unvollständige Inno-Setup-Daten.'
    }
}

function Publish-CodexInstaller {
    param(
        [Parameter(Mandatory)][string] $CompiledInstaller,
        [Parameter(Mandatory)][string] $DestinationDirectory
    )

    if (-not [System.IO.File]::Exists($CompiledInstaller) -or
        (Get-Item -LiteralPath $CompiledInstaller -ErrorAction Stop).Length -eq 0) {
        throw 'Im aktuellen Build wurde kein Installer erstellt.'
    }

    Assert-CodexInstallerHeader -Path $CompiledInstaller
    Assert-CodexInstallerPayload -Path $CompiledInstaller
    $expectedHash = (Get-FileHash -LiteralPath $CompiledInstaller -Algorithm SHA256 -ErrorAction Stop).Hash
    $null = [System.IO.Directory]::CreateDirectory($DestinationDirectory)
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

    $publishedHash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256 -ErrorAction Stop).Hash
    if ($publishedHash -ne $expectedHash) {
        throw 'Der SHA-256-Wert des Installer-Ziels stimmt nicht mit diesem Build überein.'
    }
    return [pscustomobject] @{
        Path = $destination
        Sha256 = $expectedHash
    }
}
