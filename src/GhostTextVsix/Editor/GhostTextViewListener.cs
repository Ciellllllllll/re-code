using System.ComponentModel.Composition;
using GhostTextVsix.Completion;
using GhostTextVsix.LocalAi;
using GhostTextVsix.Settings;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Operations;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;

namespace GhostTextVsix.Editor;

/// <summary>
/// コードのエディターが開くたびに、補完の機能を取り付ける。
/// </summary>
[Export(typeof(IVsTextViewCreationListener))]
[ContentType(GhostTextProviders.SupportedContentType)]
[TextViewRole(PredefinedTextViewRoles.Editable)]
[TextViewRole(PredefinedTextViewRoles.Document)]
internal sealed class GhostTextViewListener : IVsTextViewCreationListener
{
    // すべてのエディターで共有し、別のファイルに移って戻ったときも使えるようにする。
    private readonly SuggestionCache _cache = new();
    private readonly RelatedFileCollector _relatedFiles = new();

    [Import]
    internal IVsEditorAdaptersFactoryService EditorAdapters { get; set; }

    [Import]
    internal IClassificationFormatMapService FormatMapService { get; set; }

    [Import]
    internal IClassificationTypeRegistryService ClassificationTypes { get; set; }

    [Import]
    internal ITextUndoHistoryRegistry UndoHistoryRegistry { get; set; }

    [Import]
    internal ICompletionBroker CompletionBroker { get; set; }

    [Import]
    internal IAsyncCompletionBroker AsyncCompletionBroker { get; set; }

    [Import]
    internal LocalAiController LocalAi { get; set; }

    [Import]
    internal RecodeSettings Settings { get; set; }

    [Import]
    internal RecentFiles RecentFiles { get; set; }

    public void VsTextViewCreated(IVsTextView textViewAdapter)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var view = EditorAdapters.GetWpfTextView(textViewAdapter);
        if (view == null)
        {
            return;
        }

        var controller = new GhostTextController(
            view,
            GhostTextRenderer.GetOrCreate(view, FormatMapService, ClassificationTypes),
            UndoHistoryRegistry.RegisterHistory(view.TextBuffer),
            new CompletionListObserver(view, CompletionBroker, AsyncCompletionBroker),
            LocalAi,
            Settings,
            RecentFiles,
            _relatedFiles,
            _cache);
        view.Properties.AddProperty(typeof(GhostTextController), controller);
        GhostTextCommandFilter.Attach(controller, textViewAdapter);
    }
}
