# 開発用スクリプトで共通に使う関数。

# インストール済みの Visual Studio 2022 の場所を返す（エディションは問わない）。
function Get-VisualStudioPath {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    $path = & $vswhere -latest -version "[17.0,18.0)" -property installationPath
    if ([string]::IsNullOrEmpty($path)) {
        throw "Visual Studio 2022 が見つかりません。"
    }

    return $path
}

# 動作確認用の Visual Studio（Experimental Instance）だけを終了する。
function Stop-ExperimentalInstance {
    $processes = Get-CimInstance Win32_Process -Filter "Name = 'devenv.exe'" |
        Where-Object { $_.CommandLine -match '(?i)/rootsuffix[:\s]+Exp' }
    foreach ($process in $processes) {
        Stop-Process -Id $process.ProcessId -Force
        Wait-Process -Id $process.ProcessId -ErrorAction SilentlyContinue
    }
}

# コマンドを実行し、失敗したら止める。
function Invoke-Checked {
    param(
        [string]$Name,
        [string]$FilePath,
        [string[]]$Arguments
    )

    Write-Host $Name -ForegroundColor Cyan

    # -Wait は、ビルドの後も残る常駐プロセスまで待ってしまうので使わない。
    $process = Start-Process -FilePath $FilePath -ArgumentList $Arguments -NoNewWindow -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        throw "$Name に失敗しました。終了コード: $($process.ExitCode)"
    }
}
