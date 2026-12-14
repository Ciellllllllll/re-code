# re:code

Visual Studio 2022 用の AI コード補完です。入力の続きが灰色で表示され、`Tab` で確定できます。

- AI は PC の中だけで動きます。API キーも料金も不要で、コードが外に送られることはありません。
- C / C++ を中心に、Visual Studio で開けるコード全般で使えます。

## 使い方

1. [Releases](https://github.com/Ciellllllllll/re-code/releases) から `.vsix` をダウンロードし、Visual Studio を閉じてからダブルクリックします。
2. Visual Studio を開き、ツールバーの **AI 補完** を押します。
3. 初回だけ AI のダウンロードを待ちます。進み具合はボタンに表示されます。

もう一度 **AI 補完** を押すと止まります。次に Visual Studio を開いたときは、前回の状態から始まります。
Visual Studio を閉じると AI も終了します。強制終了やクラッシュの場合も残りません。

### 操作

| キー | 動作 |
|---|---|
| `Tab` | 補完をすべて確定する |
| `Ctrl` + `→` | 次の単語まで確定する |
| `Esc` | 補完を消す |
| `Ctrl` + `Alt` + `\` | 今すぐ補完する |

補完の色は、`ツール > オプション > 環境 > フォントおよび色` の「re:code 補完」で変えられます。

## 設定

`ツール > re:code > 設定...` で開きます。普段は変える必要はありません。

| 項目 | 説明 |
|---|---|
| 自動で補完する | オフにすると、`Ctrl` + `Alt` + `\` を押したときだけ補完します。 |
| モデル | 補完を作る AI。下の表から選びます。 |
| 外部の llama-server | 自分で用意した [llama-server](https://github.com/ggml-org/llama.cpp/tree/master/tools/server) の URL。コードはその URL に送られます。 |

選べるモデルは次のとおりです。動くのは選んだ1つだけです。初めて選んだときにダウンロードします。

| モデル | ダウンロード | 使う GPU メモリ | C++ の一致率 | ライセンス |
|---|---|---|---|---|
| Qwen2.5-Coder 0.5B | 0.5 GB | 0.9 GB | 54% | Apache-2.0 |
| **Qwen2.5-Coder 1.5B**（最初の設定） | 1.6 GB | 2.3 GB | 63% | Apache-2.0 |
| Qwen2.5-Coder 3B | 3.3 GB | 3.9 GB | 67% | [Qwen Research](https://huggingface.co/Qwen/Qwen2.5-Coder-3B/blob/main/LICENSE)（研究・評価のみ。商用不可） |
| Qwen2.5-Coder 7B | 4.7 GB | 5.2 GB | 72% | Apache-2.0 |
| Mellum 4B | 4.3 GB | 6.2 GB | 66% | Apache-2.0 |
| StarCoder2 3B | 3.2 GB | 3.8 GB | 66% | [BigCode OpenRAIL-M](https://huggingface.co/spaces/bigcode/bigcode-model-license-agreement)（用途の制限あり） |
| StarCoder2 7B | 4.4 GB | 5.2 GB | 68% | 同上 |
| CodeGemma 2B | 2.7 GB | 3.0 GB | 51% | [Gemma Terms of Use](https://ai.google.dev/gemma/terms)（用途の制限あり） |

一致率は、実在する C++ の行を伏せて当てさせた結果です（`tools/RecodeBench`、400問、RTX 5080）。ほかの言語では測っていません。

10分間補完を使わないと、AI は GPU メモリを空けます。次に入力すると自動で戻りますが、最初の補完だけ数秒かかります。

## 動作環境

- Visual Studio 2022（Community / Professional / Enterprise）、64 bit 版 Windows
- Vulkan に対応した GPU を推奨します。GPU がなくても CPU で動きますが、補完が出るまでの時間は長くなります。

AI の本体には [llama.cpp](https://github.com/ggml-org/llama.cpp)（MIT）を使います。モデルとともに [GitHub](https://github.com) と [Hugging Face](https://huggingface.co) からダウンロードし、`%LOCALAPPDATA%\re-code` に保存します。アンインストール後に不要なら、このフォルダーを削除してください。

## ファイルの確認

VSIX は未署名です。このリポジトリの GitHub Actions で作られたものかどうかは、次のコマンドで確認できます。

```powershell
Get-FileHash .\<VSIX のファイル名> -Algorithm SHA256   # SHA256SUMS.txt と比べる
gh attestation verify .\<VSIX のファイル名> -R Ciellllllllll/re-code
```

## 開発

.NET SDK 10 と Visual Studio 2022 が必要です。

```powershell
dotnet build GhostText.sln
dotnet test GhostText.sln

# 普段の環境に影響しない、動作確認用の Visual Studio に入れて開く
.\scripts\dev-exp.ps1 -Launch

# 配布用の VSIX を artifacts/release に作る
.\scripts\build-release.ps1
```

補完の一致率と速さは、手元の C / C++ のソースコードで測れます。ローカル AI を起動した状態で実行してください。

```powershell
$port = (Get-Content "$env:LOCALAPPDATA\re-code\server.txt")[0]
dotnet run --project tools/RecodeBench -- <ソースのフォルダー> --server "http://127.0.0.1:$port"
```
