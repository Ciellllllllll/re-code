# 配布する VSIX と、SHA-256、リリースノートを artifacts/release に作る。
param(
    [string]$Configuration = "Release",
    [string]$OutputDir = "artifacts\release",
    [switch]$LockedMode,
    [switch]$OfflineRestore,
    [switch]$Deterministic
)

$ErrorActionPreference = "Stop"

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root "src\GhostTextVsix\GhostTextVsix.csproj"
$vsix = Join-Path $root "src\GhostTextVsix\bin\$Configuration\net48\GhostTextVsix.vsix"
$output = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }

[xml]$manifest = Get-Content (Join-Path $root "src\GhostTextVsix\source.extension.vsixmanifest")
$version = $manifest.PackageManifest.Metadata.Identity.Version
$name = "re-code-v$version.vsix"

# 前回の生成物が混ざらないよう、出力先を空にしてからビルドする。
if (Test-Path $output) {
    Remove-Item $output -Recurse -Force
}

New-Item $output -ItemType Directory | Out-Null

$buildArgs = @(
    "build",
    $project,
    "-c", $Configuration,
    "-m",
    "/nodeReuse:false",
    "/p:BuildInParallel=true",
    "-v:minimal"
)

if ($LockedMode) {
    $buildArgs += "/p:RestoreLockedMode=true"
}

if ($OfflineRestore) {
    $buildArgs += "/p:RestoreSources="
    $buildArgs += "/p:RestoreIgnoreFailedSources=true"
    $buildArgs += "/p:RestoreNoHttpCache=true"
}

if ($Deterministic) {
    $buildArgs += "/p:Deterministic=true"
    $buildArgs += "/p:ContinuousIntegrationBuild=true"
}

dotnet @buildArgs
if ($LASTEXITCODE -ne 0) {
    throw "ビルドに失敗しました。終了コード: $LASTEXITCODE"
}

Copy-Item $vsix (Join-Path $output $name)
$hash = (Get-FileHash (Join-Path $output $name) -Algorithm SHA256).Hash
"$hash  $name" | Set-Content (Join-Path $output "SHA256SUMS.txt") -Encoding ascii

@"
# re:code v$version

## インストール

1. Visual Studio 2022 を終了します。
2. ``$name`` をダウンロードし、ダブルクリックします。
3. Visual Studio を開き、ツールバーの「AI 補完」を押します。

初回だけ、ローカル AI（1.6 GB）をダウンロードします。API キーは不要です。コードが PC の外に送られることはありません。

## ファイルの確認

この VSIX は未署名です。GitHub Actions で作られたものかどうかは、次のコマンドで確認できます。

``````powershell
Get-FileHash .\$name -Algorithm SHA256
gh attestation verify .\$name -R Ciellllllllll/re-code
``````
"@ | Set-Content (Join-Path $output "release-notes.md") -Encoding utf8

Get-ChildItem $output
