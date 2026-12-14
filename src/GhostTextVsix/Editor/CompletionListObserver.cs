using System;
using System.Windows.Threading;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;

namespace GhostTextVsix.Editor;

/// <summary>
/// IntelliSense の一覧で選ばれている候補を調べる。
/// 一覧の仕組みは新旧2つあり、言語によって使われるものが違うため、両方を見る。
/// </summary>
internal sealed class CompletionListObserver : IDisposable
{
    private readonly IWpfTextView _view;
    private readonly ICompletionBroker _broker;
    private readonly IAsyncCompletionBroker _asyncBroker;

    private IAsyncCompletionSession _asyncSession;
    private CompletionItem _asyncSelectedItem;
    private ICompletionSession _session;

    public CompletionListObserver(IWpfTextView view, ICompletionBroker broker, IAsyncCompletionBroker asyncBroker)
    {
        _view = view;
        _broker = broker;
        _asyncBroker = asyncBroker;
        _asyncBroker.CompletionTriggered += OnAsyncCompletionTriggered;
    }

    /// <summary>一覧が開閉したか、選ばれている候補が変わったときに起きる。</summary>
    public event EventHandler Changed;

    /// <summary>
    /// 選ばれている候補が、補完の続きと食い違うかを返す。
    /// </summary>
    public bool ConflictsWith(string suggestion)
    {
        // 入力済みの部分も含めて比べる。"std::ve" まで打って "vector" が選ばれている場合など。
        if (TryGetSelected(out var typed, out var selected))
        {
            return !(typed + suggestion).StartsWith(selected, StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>
    /// 一覧を閉じる。補完を確定した後も開いたままだと、次の Enter で一覧の候補が入り、確定したコードが消える。
    /// </summary>
    public void CloseList()
    {
        _asyncBroker.GetSession(_view)?.Dismiss();
        _broker.DismissAllSessions(_view);
    }

    public void Dispose()
    {
        _asyncBroker.CompletionTriggered -= OnAsyncCompletionTriggered;
        CloseAsyncSession();
        CloseSession();
    }

    private bool TryGetSelected(out string typed, out string selected)
    {
        typed = null;
        selected = null;
        var snapshot = _view.TextSnapshot;
        if (_asyncSession != null && !_asyncSession.IsDismissed && _asyncSelectedItem != null)
        {
            typed = GetTyped(_asyncSession.ApplicableToSpan, snapshot);
            selected = _asyncSelectedItem.InsertText;
            return true;
        }

        WatchSession();
        var set = _session?.SelectedCompletionSet;
        if (set?.SelectionStatus?.Completion == null || !set.SelectionStatus.IsSelected)
        {
            return false;
        }

        typed = GetTyped(set.ApplicableTo, snapshot);
        selected = set.SelectionStatus.Completion.InsertionText;
        return !string.IsNullOrEmpty(selected);
    }

    private string GetTyped(ITrackingSpan span, ITextSnapshot snapshot)
    {
        var start = span.GetStartPoint(snapshot);
        var caret = _view.Caret.Position.BufferPosition;
        return caret > start ? snapshot.GetText(Span.FromBounds(start, caret)) : string.Empty;
    }

    private void OnAsyncCompletionTriggered(object sender, CompletionTriggeredEventArgs args)
    {
        if (args.TextView != _view)
        {
            return;
        }

        CloseAsyncSession();
        _asyncSession = args.CompletionSession;
        _asyncSession.ItemsUpdated += OnAsyncItemsUpdated;
        _asyncSession.Dismissed += OnAsyncSessionClosed;
        _asyncSession.ItemCommitted += OnAsyncSessionClosed;
    }

    private void OnAsyncItemsUpdated(object sender, ComputedCompletionItemsEventArgs args)
    {
        // 枠だけで示される弱い選択は、Tab を押しても必ず入るとは限らないので無視する。
        var selectedItem = args.Items.UsesSoftSelection ? null : args.Items.SelectedItem;

        // この通知だけは別のスレッドから来るので、ほかの処理と重ならないよう UI スレッドに移す。
#pragma warning disable VSTHRD001
        _ = _view.VisualElement.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (_asyncSession == sender)
            {
                _asyncSelectedItem = selectedItem;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }));
#pragma warning restore VSTHRD001
    }

    private void OnAsyncSessionClosed(object sender, EventArgs args)
    {
        CloseAsyncSession();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void CloseAsyncSession()
    {
        if (_asyncSession != null)
        {
            _asyncSession.ItemsUpdated -= OnAsyncItemsUpdated;
            _asyncSession.Dismissed -= OnAsyncSessionClosed;
            _asyncSession.ItemCommitted -= OnAsyncSessionClosed;
            _asyncSession = null;
            _asyncSelectedItem = null;
        }
    }

    /// <summary>
    /// 旧方式には一覧が開いたことの通知がないため、調べるときに開いている一覧を探す。
    /// </summary>
    private void WatchSession()
    {
        if (_session != null || !_broker.IsCompletionActive(_view))
        {
            return;
        }

        _session = _broker.GetSessions(_view)[0];
        _session.SelectedCompletionSetChanged += OnSelectedSetChanged;
        _session.Dismissed += OnSessionClosed;
        _session.Committed += OnSessionClosed;
        WatchSelection(_session.SelectedCompletionSet, isWatching: true);
    }

    private void CloseSession()
    {
        if (_session != null)
        {
            WatchSelection(_session.SelectedCompletionSet, isWatching: false);
            _session.SelectedCompletionSetChanged -= OnSelectedSetChanged;
            _session.Dismissed -= OnSessionClosed;
            _session.Committed -= OnSessionClosed;
            _session = null;
        }
    }

    private void WatchSelection(CompletionSet set, bool isWatching)
    {
        if (set == null)
        {
            return;
        }

        set.SelectionStatusChanged -= OnSelectionChanged;
        if (isWatching)
        {
            set.SelectionStatusChanged += OnSelectionChanged;
        }
    }

    private void OnSelectedSetChanged(object sender, ValueChangedEventArgs<CompletionSet> args)
    {
        WatchSelection(args.OldValue, isWatching: false);
        WatchSelection(args.NewValue, isWatching: true);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSelectionChanged(object sender, ValueChangedEventArgs<CompletionSelectionStatus> args)
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSessionClosed(object sender, EventArgs args)
    {
        CloseSession();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
