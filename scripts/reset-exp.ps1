# 動作確認用の Visual Studio（Experimental Instance）の設定を、すべて初期状態に戻す。
param(
    [switch]$Launch
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vs-common.ps1")

$devenv = Join-Path (Get-VisualStudioPath) "Common7\IDE\devenv.com"

Stop-ExperimentalInstance
Invoke-Checked "初期化" $devenv @("/rootsuffix", "Exp", "/resetuserdata")
Invoke-Checked "設定の更新" $devenv @("/rootsuffix", "Exp", "/updateconfiguration")

if ($Launch) {
    Start-Process ([IO.Path]::ChangeExtension($devenv, ".exe")) -ArgumentList "/rootsuffix", "Exp"
}
