using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using GhostTextVsix.Completion;
using GhostTextVsix.LocalAi;
using GhostTextVsix.Settings;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Operations;
using Task = System.Threading.Tasks.Task;

namespace GhostTextVsix.Editor;

/// <summary>
/// 1つのエディターの補完を受け持つ。入力に合わせて補完を頼み、表示し、確定する。
/// 画面を分割した場合は、それぞれのエディターが別々に持つ。すべて UI スレッドで動く。
/// </summary>
internal sealed class GhostTextController
{
    private const int MaxSuffixLines = 64;

    // 入力が続いている間は生成しても捨てることになるので、少し待ってから頼む。
    private static readonly TimeSpan GpuDelay = TimeSpan.FromMilliseconds(75);
    private static readonly TimeSpan CpuDelay = TimeSpan.FromMilliseconds(250);

    private readonly IWpfTextView _view;
    private readonly GhostTextRenderer _renderer;
    private readonly ITextUndoHistory _undoHistory;
    private readonly CompletionListObserver _completionList;
    private readonly LocalAiController _localAi;
    private readonly RecodeSettings _settings;
    private readonly RecentFiles _recentFiles;
    private readonly RelatedFileCollector _relatedFiles;
    private readonly SuggestionCache _cache;

    // 表示中の補完と、それを頼んだ場所。入力が進んでも、頼んだときの内容のまま持つ。
    private Suggestion _suggestion;
    private Origin _origin;

    private CancellationTokenSource _request;
    private bool _isUpdateQueued;
    private bool _hasUserEdited;

    public GhostTextController(
        IWpfTextView view,
        GhostTextRenderer renderer,
        ITextUndoHistory undoHistory,
        CompletionListObserver completionList,
        LocalAiController localAi,
        RecodeSettings settings,
        RecentFiles recentFiles,
        RelatedFileCollector relatedFiles,
        SuggestionCache cache)
    {
        _view = view;
        _renderer = renderer;
        _undoHistory = undoHistory;
        _completionList = completionList;
        _localAi = localAi;
        _settings = settings;
        _recentFiles = recentFiles;
        _relatedFiles = relatedFiles;
        _cache = cache;

        _view.TextBuffer.Changed += OnTextChanged;
        _view.Caret.PositionChanged += OnCaretMoved;
        _view.Selection.SelectionChanged += OnSelectionChanged;
        _view.GotAggregateFocus += OnGotFocus;
        _view.Closed += OnClosed;
        _completionList.Changed += OnCompletionListChanged;
    }

    public bool IsVisible => _renderer.IsVisible;

    /// <summary>
    /// 設定や入力の状態に関係なく、今の位置の補完をすぐに頼む。
    /// </summary>
    public void RequestNow()
    {
        Dismiss();
        if (CanSuggest())
        {
            StartRequest(TimeSpan.Zero);
        }
    }

    /// <summary>
    /// 文字が打たれたことを受け取る。自動で入った閉じ括弧を打ったときは、カーソルが進むだけで
    /// 文字が変わらないため、OnTextChanged では分からない。
    /// </summary>
    public void NotifyTyped()
    {
        _hasUserEdited = true;
        QueueUpdate();
    }

    public void AcceptAll()
    {
        Accept(suggestion => suggestion.Text.Length);
    }

    public void AcceptNextWord()
    {
        Accept(suggestion => suggestion.GetNextWordLength());
    }

    public void Dismiss()
    {
        _request?.Cancel();
        _request = null;
        _suggestion = null;
        _origin = null;
        _renderer.Hide();
    }

    /// <summary>
    /// 表示中の補完を、指定した文字数だけ入力する。
    /// 入力した後の表示の更新は、手で打った場合と同じく Update が行う。
    /// </summary>
    private void Accept(Func<Suggestion, int> getLength)
    {
        var remaining = GetRemaining();
        if (remaining == null)
        {
            Dismiss();
            return;
        }

        _completionList.CloseList();
        var caret = _view.Caret.Position.BufferPosition;
        var line = caret.GetContainingLine();
        var text = remaining.Text.Substring(0, getLength(remaining));
        text = text.Replace("\n", GetNewLine(line));

        // 行頭での補完は、すでに入っている字下げごと置き換える。
        var replaced = remaining.Indent == null
            ? new Span(caret, 0)
            : Span.FromBounds(line.Start, caret);
        text = remaining.Indent + text;

        using (var transaction = _undoHistory.CreateTransaction("re:code の補完"))
        using (var edit = _view.TextBuffer.CreateEdit())
        {
            if (!edit.Replace(replaced, text))
            {
                return;
            }

            var snapshot = edit.Apply();
            if (edit.Canceled)
            {
                return;
            }

            _view.Caret.MoveTo(new SnapshotPoint(snapshot, replaced.Start + text.Length));
            _view.Caret.EnsureVisible();
            transaction.Complete();
        }
    }

    private string GetNewLine(ITextSnapshotLine line)
    {
        // 最後の行には改行がないので、1つ上の行に合わせる。
        if (line.LineBreakLength == 0 && line.LineNumber > 0)
        {
            line = line.Snapshot.GetLineFromLineNumber(line.LineNumber - 1);
        }

        return line.LineBreakLength > 0
            ? line.GetLineBreakText()
            : _view.Options.GetOptionValue(DefaultOptions.NewLineCharacterOptionId);
    }

    private void OnTextChanged(object sender, TextContentChangedEventArgs args)
    {
        // 元に戻す操作や、ほかの場所から変えられた場合は、補完を頼まない。
        var caret = _view.Caret.Position.BufferPosition.TranslateTo(args.After, PointTrackingMode.Positive);
        var isUserEdit = _view.HasAggregateFocus
            && _undoHistory.State == TextUndoHistoryState.Idle
            && args.Changes.Any(change => change.NewSpan.Contains(caret) || change.NewSpan.End == caret);
        _hasUserEdited |= isUserEdit;
        QueueUpdate();
    }

    private void OnCaretMoved(object sender, CaretPositionChangedEventArgs args)
    {
        QueueUpdate();
    }

    private void OnSelectionChanged(object sender, EventArgs args)
    {
        QueueUpdate();
    }

    private void OnCompletionListChanged(object sender, EventArgs args)
    {
        QueueUpdate();
    }

    private void OnGotFocus(object sender, EventArgs args)
    {
        _recentFiles.Add(GetFilePath());
    }

    private void OnClosed(object sender, EventArgs args)
    {
        Dismiss();
        _view.TextBuffer.Changed -= OnTextChanged;
        _view.Caret.PositionChanged -= OnCaretMoved;
        _view.Selection.SelectionChanged -= OnSelectionChanged;
        _view.GotAggregateFocus -= OnGotFocus;
        _view.Closed -= OnClosed;
        _completionList.Changed -= OnCompletionListChanged;
        _completionList.Dispose();
    }

    /// <summary>
    /// 1回の入力で、文字・カーソル・自動で閉じる括弧などが続けて変わる。
    /// 途中の状態で判断しないよう、すべて終わってから画面が描かれる前に1回だけ更新する。
    /// </summary>
    private void QueueUpdate()
    {
        if (_isUpdateQueued)
        {
            return;
        }

        _isUpdateQueued = true;
#pragma warning disable VSTHRD001
        _ = _view.VisualElement.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Update));
#pragma warning restore VSTHRD001
    }

    private void Update()
    {
        var hasUserEdited = _hasUserEdited;
        _hasUserEdited = false;
        _isUpdateQueued = false;
        if (_view.IsClosed)
        {
            return;
        }

        // 補完どおりに打っている間は、残りを表示し続ける。
        if (CanSuggest() && Refresh())
        {
            return;
        }

        // 生成を待っているだけで、入力もカーソルも変わっていなければ、待ち続ける。
        if (!hasUserEdited && _request != null && _origin != null && _origin.IsAt(_view) && CanSuggest())
        {
            return;
        }

        Dismiss();
        if (hasUserEdited && _settings.IsAutoCompletionEnabled && CanSuggest() && !IsInsideWord())
        {
            StartRequest(_localAi.IsGpuAvailable ? GpuDelay : CpuDelay);
        }
    }

    /// <summary>
    /// 補完の残りを表示し直す。今のカーソル位置で使える補完がなければ false を返す。
    /// </summary>
    private bool Refresh()
    {
        var remaining = GetRemaining();
        if (remaining == null)
        {
            return false;
        }

        // IntelliSense で別の候補を選んでいる間は、Tab で入るものが紛らわしいので隠す。
        if (_completionList.ConflictsWith(remaining.Text))
        {
            _renderer.Hide();
        }
        else
        {
            _renderer.Show(remaining.Text);
        }

        return true;
    }

    /// <summary>
    /// 表示中の補完のうち、まだ入力していない部分を返す。
    /// </summary>
    private Suggestion GetRemaining()
    {
        if (_suggestion == null || !_origin.TryGetTyped(_view, out var typed))
        {
            return null;
        }

        var remaining = _suggestion.Follow(_origin.LinePrefix, typed);
        return remaining == null || remaining.IsEmpty ? null : remaining;
    }

    private bool CanSuggest()
    {
        return !_view.IsClosed
            && _view.Selection.IsEmpty
            && !_view.GetMultiSelectionBroker().HasMultipleSelections

            // 日本語入力の変換中。
            && _view.ProvisionalTextHighlight == null;
    }

    /// <summary>
    /// カーソルが単語の途中にあるか。書きかけの単語を直している最中の補完は邪魔になる。
    /// </summary>
    private bool IsInsideWord()
    {
        var caret = _view.Caret.Position.BufferPosition;
        return caret.Position < caret.Snapshot.Length && Suggestion.IsWordCharacter(caret.GetChar());
    }

    private void StartRequest(TimeSpan delay)
    {
        var client = _localAi.Client;
        var filePath = GetFilePath();
        if (client == null || (filePath != null && !PathFilter.IsAllowed(filePath)))
        {
            return;
        }

        var origin = new Origin(_view);
        var context = CreateContext(Array.Empty<RelatedFile>());
        var cached = _cache.Find(context);
        _origin = origin;
        if (cached != null)
        {
            _suggestion = cached;
            Refresh();
            return;
        }

        var snapshot = _view.TextSnapshot;
        var recentFiles = _recentFiles.Paths;
        var request = new CancellationTokenSource();
        _request = request;
        Task.Run(() => RunRequestAsync(delay, client, context, filePath, snapshot, recentFiles, request))
            .FileAndForget("re-code/completion");
    }

    private async Task RunRequestAsync(
        TimeSpan delay,
        InfillClient client,
        CompletionContext context,
        string filePath,
        ITextSnapshot snapshot,
        IReadOnlyList<string> recentFiles,
        CancellationTokenSource request)
    {
        try
        {
            await Task.Delay(delay, request.Token).ConfigureAwait(false);
            await GenerateAsync(client, context, filePath, snapshot, recentFiles, request).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 入力が続いたので、新しい依頼に置き換わった。
        }
        catch (Exception exception)
        {
            await _localAi.ReportFailureAsync(client, exception).ConfigureAwait(false);
        }
    }

    private async Task GenerateAsync(
        InfillClient client,
        CompletionContext context,
        string filePath,
        ITextSnapshot snapshot,
        IReadOnlyList<string> recentFiles,
        CancellationTokenSource request)
    {
        // CPU では読み込みに時間がかかるため、ほかのファイルは渡さない。
        if (_localAi.IsGpuAvailable && filePath != null)
        {
            const int maxHeadLength = 20_000;
            const int maxRelatedLength = 12_000;
            var head = snapshot.GetText(0, Math.Min(snapshot.Length, maxHeadLength));
            context = context.WithRelatedFiles(
                _relatedFiles.Collect(filePath, head, recentFiles, maxRelatedLength));
        }

        var suggestion = await client
            .CompleteAsync(context, partial => _ = ShowAsync(partial, request), request.Token)
            .ConfigureAwait(false);
        await ShowAsync(suggestion, request).ConfigureAwait(false);
        if (suggestion == null)
        {
            return;
        }

        _cache.Add(context, suggestion);

        // 確定した後の続きを先に作っておき、Tab を続けて押せるようにする。
        if (_localAi.IsGpuAvailable && !context.IsMidLine)
        {
            var next = context.Advance(suggestion);
            var nextSuggestion = await client.CompleteAsync(next, null, request.Token).ConfigureAwait(false);
            if (nextSuggestion != null)
            {
                _cache.Add(next, nextSuggestion);
            }
        }
    }

    private async Task ShowAsync(Suggestion suggestion, CancellationTokenSource request)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        if (_request != request)
        {
            return;
        }

        _suggestion = suggestion;
        if (!CanSuggest() || !Refresh())
        {
            _renderer.Hide();
        }
    }

    private CompletionContext CreateContext(IReadOnlyList<RelatedFile> relatedFiles)
    {
        var caret = _view.Caret.Position.BufferPosition;
        var snapshot = caret.Snapshot;
        var caretLine = caret.GetContainingLine().LineNumber;
        var maxPrefixLines = _localAi.IsGpuAvailable ? 256 : 64;
        var first = snapshot.GetLineFromLineNumber(CompletionContext.GetFirstLine(caretLine, maxPrefixLines));
        var last = snapshot.GetLineFromLineNumber(Math.Min(snapshot.LineCount - 1, caretLine + MaxSuffixLines));
        var window = snapshot.GetText(Span.FromBounds(first.Start, last.End));
        return CompletionContext.Create(window, caret - first.Start, relatedFiles);
    }

    private string GetFilePath()
    {
        return _view.TextDataModel.DocumentBuffer.Properties.TryGetProperty(
            typeof(ITextDocument), out ITextDocument document)
            ? document.FilePath
            : null;
    }

    /// <summary>
    /// 補完を頼んだ場所。
    /// </summary>
    private sealed class Origin
    {
        private readonly ITrackingPoint _lineStart;
        private readonly string _lineSuffix;

        public Origin(ITextView view)
        {
            var caret = view.Caret.Position.BufferPosition;
            var line = caret.GetContainingLine();
            _lineStart = caret.Snapshot.CreateTrackingPoint(line.Start, PointTrackingMode.Negative);
            LinePrefix = caret.Snapshot.GetText(Span.FromBounds(line.Start, caret));
            _lineSuffix = GetLineSuffix(caret);
        }

        public string LinePrefix { get; }

        public bool IsAt(ITextView view)
        {
            return TryGetTyped(view, out var typed) && typed == LinePrefix;
        }

        /// <summary>
        /// 頼んだ行の行頭から、今のカーソルまでの文字列を返す。
        /// カーソルの右の文字が変わっていたら、補完の前提が崩れているので false を返す。
        /// </summary>
        public bool TryGetTyped(ITextView view, out string typed)
        {
            typed = null;
            var caret = view.Caret.Position.BufferPosition;
            var start = _lineStart.GetPosition(caret.Snapshot);
            if (caret < start || GetLineSuffix(caret) != _lineSuffix)
            {
                return false;
            }

            typed = CompletionContext.NormalizeNewLines(caret.Snapshot.GetText(Span.FromBounds(start, caret)));
            return true;
        }

        private static string GetLineSuffix(SnapshotPoint caret)
        {
            return caret.Snapshot.GetText(Span.FromBounds(caret, caret.GetContainingLine().End)).TrimEnd();
        }
    }
}
