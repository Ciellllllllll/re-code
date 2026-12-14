using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace GhostTextVsix.Settings;

/// <summary>
/// ツール > オプション > re:code の画面。
/// </summary>
[ComVisible(true)]
[Guid("E0C53F0B-6C6E-4A4B-9E0D-4C2E6A0C5B11")]
public sealed class RecodeOptionsPage : DialogPage
{
    internal event EventHandler Applied;

    [Category("補完")]
    [DisplayName("自動で補完する")]
    [Description("オフにすると、Ctrl+Alt+\\ を押したときだけ補完します。")]
    [DefaultValue(true)]
    [TypeConverter(typeof(OnOffConverter))]
    public bool IsAutoCompletionEnabled { get; set; } = true;

    [Category("ローカル AI")]
    [DisplayName("モデル")]
    [Description("かっこ内は使う GPU メモリです。動くのは選んだ1つだけで、10分使わなければメモリを空けます。初めて使うモデルはダウンロードします。「研究・評価用」は商用利用ができません。")]
    [DefaultValue(ModelChoice.Qwen15B)]
    [TypeConverter(typeof(ModelChoiceConverter))]
    public ModelChoice Model { get; set; } = ModelChoice.Qwen15B;

    [Category("ローカル AI")]
    [DisplayName("外部の llama-server")]
    [Description("自分で用意した llama-server を使う場合の URL。空欄なら内蔵のものを使います。")]
    [DefaultValue("")]
    public string ExternalServerUrl { get; set; } = string.Empty;

    /// <summary>前回ローカル AI を起動したままにしたか。次回は自動で起動する。</summary>
    [Browsable(false)]
    public bool IsLocalAiEnabled { get; set; }

    protected override void OnApply(PageApplyEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ExternalServerUrl) && RecodeSettings.ParseServerUrl(ExternalServerUrl) == null)
        {
            e.ApplyBehavior = ApplyKind.CancelNoNavigate;
            VsShellUtilities.ShowMessageBox(
                Site,
                "URL は http://127.0.0.1:8080 の形で入力してください。",
                "外部の llama-server",
                OLEMSGICON.OLEMSGICON_WARNING,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            return;
        }

        base.OnApply(e);
        Applied?.Invoke(this, EventArgs.Empty);
    }
}
