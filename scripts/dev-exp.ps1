# 拡張機能をビルドし、動作確認用の Visual Studio（Experimental Instance）に入れる。
param(
    # 入れた後に Visual Studio を開く。
    [switch]$Launch,

    # 一緒に開くソリューションかファイル。
    [string]$Open = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vs-common.ps1")

$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root "src\GhostTextVsix\GhostTextVsix.csproj"
$vsix = Join-Path $root "src\GhostTextVsix\bin\Debug\net48\GhostTextVsix.vsix"
$ide = Join-Path (Get-VisualStudioPath) "Common7\IDE"
$extensionId = "GhostTextVsix.0fd3a8ea-948f-4c4c-97b0-3bba43fc8630"

Stop-ExperimentalInstance
Invoke-Checked "ビルド" "dotnet" @("build", "`"$project`"", "-c", "Debug", "-v", "quiet")

# 同じバージョンは上書きできないので、先に取り除く。入っていない場合の失敗は無視する。
$installer = Join-Path $ide "VSIXInstaller.exe"
Start-Process $installer -ArgumentList "/quiet", "/rootSuffix:Exp", "/uninstall:$extensionId" -Wait
Invoke-Checked "インストール" $installer @("/quiet", "/rootSuffix:Exp", "`"$vsix`"")
Invoke-Checked "設定の更新" (Join-Path $ide "devenv.com") @("/rootsuffix", "Exp", "/updateconfiguration")

if ($Launch) {
    $arguments = @("/rootsuffix", "Exp")
    if ($Open -ne "") {
        $arguments += "`"$Open`""
    }

    Start-Process (Join-Path $ide "devenv.exe") -ArgumentList $arguments
}
