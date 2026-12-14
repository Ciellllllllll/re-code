using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.Tagging;
using Microsoft.VisualStudio.Utilities;

namespace GhostTextVsix.Editor;

/// <summary>
/// 補完を描く GhostTextRenderer を、エディターの表示の仕組みに登録する。
/// </summary>
[Export(typeof(IViewTaggerProvider))]
[Export(typeof(ILineTransformSourceProvider))]
[ContentType(SupportedContentType)]
[TextViewRole(PredefinedTextViewRoles.Document)]
[TagType(typeof(IntraTextAdornmentTag))]
internal sealed class GhostTextProviders : IViewTaggerProvider, ILineTransformSourceProvider
{
    /// <summary>補完の対象。C/C++ を含む、すべてのコードファイル。</summary>
    public const string SupportedContentType = "code";

    private readonly IClassificationFormatMapService _formatMapService;
    private readonly IClassificationTypeRegistryService _classificationTypes;

    [ImportingConstructor]
    public GhostTextProviders(
        IClassificationFormatMapService formatMapService,
        IClassificationTypeRegistryService classificationTypes)
    {
        _formatMapService = formatMapService;
        _classificationTypes = classificationTypes;
    }

    [Export]
    [Name(GhostTextRenderer.LayerName)]
    [Order(After = PredefinedAdornmentLayers.Text)]
    internal static AdornmentLayerDefinition Layer { get; set; }

    public ITagger<T> CreateTagger<T>(ITextView textView, ITextBuffer buffer)
        where T : ITag
    {
        return textView is IWpfTextView view && buffer == textView.TextBuffer
            ? GetRenderer(view) as ITagger<T>
            : null;
    }

    public ILineTransformSource Create(IWpfTextView textView)
    {
        return GetRenderer(textView);
    }

    private GhostTextRenderer GetRenderer(IWpfTextView view)
    {
        return GhostTextRenderer.GetOrCreate(view, _formatMapService, _classificationTypes);
    }
}
