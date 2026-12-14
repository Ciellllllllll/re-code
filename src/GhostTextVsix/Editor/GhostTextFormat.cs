using System.ComponentModel.Composition;
using System.Windows.Media;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace GhostTextVsix.Editor;

/// <summary>
/// 補完の見た目。「フォントおよび色」の「re:code 補完」で変更できる。
/// </summary>
[Export(typeof(EditorFormatDefinition))]
[ClassificationType(ClassificationTypeNames = Name)]
[Name(Name)]
[UserVisible(true)]
[Order(After = Priority.Default)]
internal sealed class GhostTextFormat : ClassificationFormatDefinition
{
    public const string Name = "re-code ghost text";

    public GhostTextFormat()
    {
        DisplayName = "re:code 補完";

        // 明るいテーマでも暗いテーマでも、本文より控えめに読める灰色。
        ForegroundColor = Color.FromRgb(0x8A, 0x8A, 0x8A);
    }

    [Export]
    [Name(Name)]
    [BaseDefinition("text")]
    internal static ClassificationTypeDefinition Definition { get; set; }
}
