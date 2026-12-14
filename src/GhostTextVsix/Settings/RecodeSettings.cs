using System;
using System.ComponentModel.Composition;

namespace GhostTextVsix.Settings;

/// <summary>
/// 今の設定。オプション画面の値を、検証してから持つ。
/// </summary>
[Export]
internal sealed class RecodeSettings
{
    public bool IsAutoCompletionEnabled { get; private set; } = true;

    public ModelChoice Model { get; private set; } = ModelChoice.Qwen15B;

    /// <summary>自分で用意した llama-server の URL。内蔵のものを使う場合は null。</summary>
    public Uri ExternalServerUrl { get; private set; }

    /// <summary>
    /// オプション画面の値を反映する。ローカル AI の起動し直しが必要なら true を返す。
    /// </summary>
    public bool Apply(RecodeOptionsPage page)
    {
        var externalServerUrl = ParseServerUrl(page.ExternalServerUrl);
        var needsRestart = page.Model != Model || externalServerUrl != ExternalServerUrl;

        IsAutoCompletionEnabled = page.IsAutoCompletionEnabled;
        Model = page.Model;
        ExternalServerUrl = externalServerUrl;
        return needsRestart;
    }

    /// <summary>
    /// URL を解釈する。空欄か、http(s) の URL でなければ null を返す。
    /// </summary>
    public static Uri ParseServerUrl(string text)
    {
        if (!Uri.TryCreate(text?.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        return url;
    }
}
