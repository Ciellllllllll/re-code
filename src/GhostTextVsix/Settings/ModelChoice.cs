namespace GhostTextVsix.Settings;

/// <summary>
/// 使うモデル。ほかのソフトと同時に使えるよう、精度の割にメモリを使わない Qwen15B を既定にする。
/// </summary>
public enum ModelChoice
{
    Qwen05B,
    Qwen15B,
    Qwen3B,
    Qwen7B,
    Mellum4B,
    StarCoder3B,
    StarCoder7B,
    CodeGemma2B
}
