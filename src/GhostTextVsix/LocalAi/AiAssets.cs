using System;
using System.Collections.Generic;
using GhostTextVsix.Settings;

namespace GhostTextVsix.LocalAi;

/// <summary>
/// ダウンロードするファイル。内容が差し替わっても気付けるよう、ハッシュ値を固定する。
/// </summary>
internal sealed class AiAsset
{
    public AiAsset(string fileName, string url, long size, string sha256, string serverArguments = "")
    {
        FileName = fileName;
        Url = new Uri(url);
        Size = size;
        Sha256 = sha256;
        ServerArguments = serverArguments;
    }

    public string FileName { get; }

    public Uri Url { get; }

    public long Size { get; }

    public string Sha256 { get; }

    /// <summary>このモデルだけに必要な、llama-server の起動オプション。</summary>
    public string ServerArguments { get; }
}

/// <summary>
/// 使用する実行ファイルとモデルの一覧。
/// モデルのライセンスはそれぞれ異なるので、README.md に載せる。
/// </summary>
internal static class AiAssets
{
    public const string ServerVersion = "b12870";

    /// <summary>
    /// GPU 用（Vulkan）の llama.cpp。CPU 用の部品も含むので、GPU がない PC でもそのまま動く。
    /// </summary>
    public static readonly AiAsset Server = new(
        "llama-b12870-bin-win-vulkan-x64.zip",
        "https://github.com/ggml-org/llama.cpp/releases/download/b12870/llama-b12870-bin-win-vulkan-x64.zip",
        39466617,
        "7f24623bb33948e04ca9310343cb9da4bc7c4a46e3993a58ff011d02ff201ed0");

    // llama-server は Qwen 以外のファイルの区切り記号を知らないので、記号の番号を教える。
    // 教えないと、ほかのファイルの内容を編集中のコードと混同して精度が落ちる。
    private const string CodeGemmaArguments = "--override-kv tokenizer.ggml.fim_sep_token_id=int:70";

    // 配布されているファイルに単語の区切り方が書かれていないので、それも教える。
    private const string StarCoderArguments = "--override-kv tokenizer.ggml.fim_sep_token_id=int:6"
        + ",tokenizer.ggml.fim_rep_token_id=int:5,tokenizer.ggml.pre=str:starcoder";

    // カーソルより後ろのコードを先に渡す形で学習している。
    // 読んだ文脈を覚えるメモリがほかのモデルより大幅に多いので、精度が落ちない範囲で圧縮する。
    private const string MellumArguments = "--spm-infill --cache-type-k q8_0 --cache-type-v q8_0"
        + " --override-kv tokenizer.ggml.fim_sep_token_id=int:5";

    private static readonly IReadOnlyDictionary<ModelChoice, AiAsset> Models = new Dictionary<ModelChoice, AiAsset>
    {
        [ModelChoice.Qwen05B] = new(
            "qwen2.5-coder-0.5b-q8_0.gguf",
            "https://huggingface.co/ggml-org/Qwen2.5-Coder-0.5B-Q8_0-GGUF/resolve/5788aee90e725673490be18f553d234feaa8303d/qwen2.5-coder-0.5b-q8_0.gguf",
            531068128,
            "d0f8cd6c49bab52a0abdbe47948518b1f4d9b1a8a2a6825099cea31cea10ac56"),
        [ModelChoice.Qwen15B] = new(
            "qwen2.5-coder-1.5b-q8_0.gguf",
            "https://huggingface.co/ggml-org/Qwen2.5-Coder-1.5B-Q8_0-GGUF/resolve/8be1b8a895a84beea772817caaa71eba6b6e0d07/qwen2.5-coder-1.5b-q8_0.gguf",
            1646573056,
            "29871c94d15727a6e243f79a37113d4ae625a6215b5e800bf41a23af2da32832"),
        [ModelChoice.Qwen3B] = new(
            "qwen2.5-coder-3b-q8_0.gguf",
            "https://huggingface.co/ggml-org/Qwen2.5-Coder-3B-Q8_0-GGUF/resolve/9c1de162ae417c9c3aacde97c729c4128de047d8/qwen2.5-coder-3b-q8_0.gguf",
            3285476160,
            "a522a906e299ed34db738b9626b2cd0da9e446c14674468a22fc2eae3dbd344d"),
        [ModelChoice.Qwen7B] = new(
            "Qwen2.5-Coder-7B.Q4_K_M.gguf",
            "https://huggingface.co/QuantFactory/Qwen2.5-Coder-7B-GGUF/resolve/16ba6b11abac189c8f28fa0ddfa5619c4243a0db/Qwen2.5-Coder-7B.Q4_K_M.gguf",
            4683073824,
            "06464f568e707c24e1decee3827a0fae01071734f054892a1f3ec071099f1794"),
        [ModelChoice.Mellum4B] = new(
            "mellum-4b-sft-all.Q8_0.gguf",
            "https://huggingface.co/JetBrains/Mellum-4b-sft-all-gguf/resolve/9422dbcd79d338f74a6ade269b53e5bdf9c00ee9/mellum-4b-sft-all.Q8_0.gguf",
            4274519520,
            "cc6226ab0c6809e384ca706a8290a5ac0b0bbe975bdc03760bed7d502a3b5103",
            MellumArguments),
        [ModelChoice.StarCoder3B] = new(
            "starcoder2-3b-Q8_0.gguf",
            "https://huggingface.co/second-state/StarCoder2-3B-GGUF/resolve/7fca3e2da2ce31df411461e2cb9cae2d2b492f35/starcoder2-3b-Q8_0.gguf",
            3224556608,
            "b4cbf961fa378b1a9f86d5930d3fcb0c31bacfd3ad64fcd27aca680b10059ff8",
            StarCoderArguments),
        [ModelChoice.StarCoder7B] = new(
            "starcoder2-7b-Q4_K_M.gguf",
            "https://huggingface.co/second-state/StarCoder2-7B-GGUF/resolve/b5a3389fafb6c1686d221d4400ee3be5a702bcde/starcoder2-7b-Q4_K_M.gguf",
            4402887488,
            "d6d6e50fa0c240bb5ea13bae6c06e7d3dbb689b0edc55b3610c867c44d9baa7b",
            StarCoderArguments),
        [ModelChoice.CodeGemma2B] = new(
            "codegemma-2b-Q8_0.gguf",
            "https://huggingface.co/bartowski/codegemma-2b-GGUF/resolve/4c371c2e831eebf3de95e32c841c8b38d4d9502e/codegemma-2b-Q8_0.gguf",
            2669069440,
            "b2afa04a0561c7269016e4d5c0e0f80c2b09b2c166d999ada2b1956c30aaf621",
            CodeGemmaArguments)
    };

    public static AiAsset GetModel(ModelChoice choice)
    {
        return Models[choice];
    }
}
