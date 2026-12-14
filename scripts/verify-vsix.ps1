param(
    [Parameter(Mandatory = $true)]
    [string]$VsixPath,
    [string]$ManifestPath = "src\GhostTextVsix\source.extension.vsixmanifest",
    [string]$ExpectedVersion = ""
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

$resolvedVsix = if (Test-Path -LiteralPath $VsixPath -PathType Container) {
    (Get-ChildItem -LiteralPath $VsixPath -Filter *.vsix | Select-Object -First 1)
}
else {
    Get-Item -LiteralPath $VsixPath -ErrorAction SilentlyContinue
}

if ($null -eq $resolvedVsix) {
    throw "VSIX package was not found at $VsixPath."
}

if ([string]::IsNullOrWhiteSpace($ExpectedVersion)) {
    [xml]$sourceManifest = Get-Content -LiteralPath $ManifestPath
    $srcNs = New-Object System.Xml.XmlNamespaceManager($sourceManifest.NameTable)
    $srcNs.AddNamespace("vsix", "http://schemas.microsoft.com/developer/vsx-schema/2011")
    $ExpectedVersion = $sourceManifest.SelectSingleNode("/vsix:PackageManifest/vsix:Metadata/vsix:Identity", $srcNs).Version
}

$zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedVsix.FullName)
try {
    $entryMap = @{}
    foreach ($entry in $zip.Entries) {
        $entryMap[$entry.FullName] = $entry
    }

    $requiredEntries = @(
        "[Content_Types].xml",
        "extension.vsixmanifest",
        "GhostTextVsix.dll",
        "GhostTextVsix.pkgdef"
    )

    foreach ($required in $requiredEntries) {
        if (-not $entryMap.ContainsKey($required)) {
            throw "Required VSIX entry missing: $required"
        }
        if ($entryMap[$required].Length -le 0) {
            throw "Required VSIX entry is empty: $required"
        }
    }

    $leakedPdb = @($zip.Entries | Where-Object { $_.FullName -like "*.pdb" })
    if ($leakedPdb.Count -gt 0) {
        $names = ($leakedPdb | ForEach-Object { $_.FullName }) -join ", "
        throw "Debug symbols (.pdb) must not be packaged in VSIX: $names"
    }

    $manifestStream = $entryMap["extension.vsixmanifest"].Open()
    try {
        $reader = New-Object System.IO.StreamReader($manifestStream)
        [xml]$packagedManifest = $reader.ReadToEnd()
    }
    finally {
        $manifestStream.Dispose()
    }

    $pkgNs = New-Object System.Xml.XmlNamespaceManager($packagedManifest.NameTable)
    $pkgNs.AddNamespace("vsix", "http://schemas.microsoft.com/developer/vsx-schema/2011")
    $packagedVersion = $packagedManifest.SelectSingleNode("/vsix:PackageManifest/vsix:Metadata/vsix:Identity", $pkgNs).Version
    if ($packagedVersion -ne $ExpectedVersion) {
        throw "Packaged VSIX manifest version ($packagedVersion) does not match expected version ($ExpectedVersion)."
    }

    $pkgdefStream = $entryMap["GhostTextVsix.pkgdef"].Open()
    try {
        $pkgdefReader = New-Object System.IO.StreamReader($pkgdefStream)
        $pkgdefText = $pkgdefReader.ReadToEnd()
    }
    finally {
        $pkgdefStream.Dispose()
    }

    if ($pkgdefText -notmatch '\[\$RootKey\$\\Packages\\') {
        throw "GhostTextVsix.pkgdef does not contain a valid VS Package registration."
    }

    $sha256 = (Get-FileHash -LiteralPath $resolvedVsix.FullName -Algorithm SHA256).Hash
    $sizeKb = [math]::Round($resolvedVsix.Length / 1KB, 2)

    Write-Host "Verified VSIX: $($resolvedVsix.Name) (v$packagedVersion, ${sizeKb} KB, $($zip.Entries.Count) files, SHA256=$sha256)" -ForegroundColor Green

    if (-not [string]::IsNullOrWhiteSpace($env:GITHUB_STEP_SUMMARY)) {
        @(
            "### VSIX Verification Passed",
            "",
            "| Field | Value |",
            "| --- | --- |",
            "| Package | ``$($resolvedVsix.Name)`` |",
            "| Version | ``$packagedVersion`` |",
            "| Size | ``${sizeKb} KB`` ($($zip.Entries.Count) files) |",
            "| SHA-256 | ``$sha256`` |"
        ) | Out-File -FilePath $env:GITHUB_STEP_SUMMARY -Encoding utf8 -Append
    }
}
finally {
    $zip.Dispose()
}
