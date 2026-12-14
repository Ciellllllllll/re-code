using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.Tagging;

namespace GhostTextVsix.Editor;

/// <summary>
/// 補完をエディターに描く。既存のコードと重ならないよう、次の2つを使い分ける。
/// - カーソルの右に文字がある場合: 行の中に場所を作り、右の文字を押し出す（ITagger）。
/// - 2行目以降: カーソル行の下に行数分の余白を作り、そこに描く（ILineTransformSource）。
/// </summary>
internal sealed class GhostTextRenderer : ITagger<IntraTextAdornmentTag>, ILineTransformSource
{
    public const string LayerName = "re-code ghost text";

    private readonly IWpfTextView _view;
    private readonly IClassificationFormatMap _formatMap;
    private readonly IClassificationType _classificationType;

    private ITrackingPoint _position;
    private int _virtualSpaces;
    private string[] _lines = Array.Empty<string>();
    private bool _isInline;

    private GhostTextRenderer(
        IWpfTextView view,
        IClassificationFormatMap formatMap,
        IClassificationType classificationType)
    {
        _view = view;
        _formatMap = formatMap;
        _classificationType = classificationType;
        _view.LayoutChanged += OnLayoutChanged;
    }

    public event EventHandler<SnapshotSpanEventArgs> TagsChanged;

    public bool IsVisible => _position != null;

    public static GhostTextRenderer GetOrCreate(
        IWpfTextView view,
        IClassificationFormatMapService formatMapService,
        IClassificationTypeRegistryService classificationTypes)
    {
        return view.Properties.GetOrCreateSingletonProperty(() => new GhostTextRenderer(
            view,
            formatMapService.GetClassificationFormatMap(view),
            classificationTypes.GetClassificationType(GhostTextFormat.Name)));
    }

    /// <summary>
    /// カーソル位置に補完を表示する。すでに表示している場合は置き換える。
    /// </summary>
    public void Show(string text)
    {
        var caret = _view.Caret.Position;
        var position = caret.BufferPosition;
        var lines = ExpandTabs(text).Split('\n');
        var isInline = !string.IsNullOrWhiteSpace(
            _view.TextSnapshot.GetText(Span.FromBounds(position, position.GetContainingLine().End)));
        if (IsVisible
            && _position.GetPoint(_view.TextSnapshot) == position
            && _virtualSpaces == caret.VirtualSpaces
            && _isInline == isInline
            && _lines.SequenceEqual(lines))
        {
            return;
        }

        Update(() =>
        {
            _position = _view.TextSnapshot.CreateTrackingPoint(position, PointTrackingMode.Positive);
            _virtualSpaces = caret.VirtualSpaces;
            _lines = lines;
            _isInline = isInline;
        });
    }

    public void Hide()
    {
        if (!IsVisible)
        {
            return;
        }

        Update(() =>
        {
            _position = null;
            _lines = Array.Empty<string>();
        });
    }

    public IEnumerable<ITagSpan<IntraTextAdornmentTag>> GetTags(NormalizedSnapshotSpanCollection spans)
    {
        if (!IsVisible || !_isInline || spans.Count == 0)
        {
            yield break;
        }

        var span = new SnapshotSpan(_position.GetPoint(spans[0].Snapshot), 0);
        if (!spans.Any(candidate => candidate.Contains(span) || candidate.End == span.Start))
        {
            yield break;
        }

        var source = _view.FormattedLineSource;
        var tag = new IntraTextAdornmentTag(
            CreateTextBlock(_lines[0]),
            removalCallback: null,
            topSpace: 0,
            baseline: source.TextHeightAboveBaseline,
            textHeight: source.TextHeightAboveBaseline + source.TextHeightBelowBaseline,
            bottomSpace: 0,
            affinity: PositionAffinity.Successor);
        yield return new TagSpan<IntraTextAdornmentTag>(span, tag);
    }

    public LineTransform GetLineTransform(ITextViewLine line, double yPosition, ViewRelativePosition placement)
    {
        var transform = line.DefaultLineTransform;
        if (_lines.Length < 2 || !ContainsPosition(line))
        {
            return transform;
        }

        var space = (_lines.Length - 1) * _view.LineHeight;
        return new LineTransform(transform.TopSpace, transform.BottomSpace + space, transform.VerticalScale, transform.Right);
    }

    /// <summary>
    /// 表示の内容を変え、影響する行を描き直させる。
    /// </summary>
    private void Update(Action change)
    {
        var snapshot = _view.TextSnapshot;
        var wasInline = _isInline;
        var oldLineCount = _lines.Length;
        var oldPosition = _position?.GetPoint(snapshot);
        change();

        GetLayer().RemoveAllAdornments();
        foreach (var position in new[] { oldPosition, _position?.GetPoint(snapshot) }.OfType<SnapshotPoint>().Distinct())
        {
            if (wasInline || _isInline)
            {
                TagsChanged?.Invoke(this, new SnapshotSpanEventArgs(position.GetContainingLine().Extent));
            }
        }

        if (!IsVisible)
        {
            _isInline = false;
        }

        if (oldLineCount > 1 || _lines.Length > 1)
        {
            Relayout();
        }

        Draw();
    }

    /// <summary>
    /// 行の下の余白を計算し直させる。画面が動かないよう、一番上の行を同じ位置に置き直す。
    /// </summary>
    private void Relayout()
    {
        if (_view.InLayout || _view.IsClosed || _view.TextViewLines == null)
        {
            return;
        }

        var top = _view.TextViewLines.FirstVisibleLine;
        _view.DisplayTextLineContainingBufferPosition(top.Start, top.Top - _view.ViewportTop, ViewRelativePosition.Top);
    }

    private void OnLayoutChanged(object sender, TextViewLayoutChangedEventArgs args)
    {
        // 描いたものは行と一緒に動く。行が作り直されたときだけ描き直す。
        if (IsVisible && args.NewOrReformattedLines.Any(ContainsPosition))
        {
            GetLayer().RemoveAllAdornments();
            Draw();
        }
    }

    private void Draw()
    {
        if (!IsVisible || _view.InLayout || _view.TextViewLines == null)
        {
            return;
        }

        var position = _position.GetPoint(_view.TextSnapshot);
        var line = _view.TextViewLines.GetTextViewLineContainingBufferPosition(position);
        if (line == null)
        {
            return;
        }

        if (!_isInline)
        {
            var left = line.GetCharacterBounds(new VirtualSnapshotPoint(position, _virtualSpaces)).Left;
            AddLine(line, _lines[0], left, line.TextTop);
        }

        for (var i = 1; i < _lines.Length; i++)
        {
            AddLine(line, _lines[i], line.TextLeft, line.TextTop + (i * _view.LineHeight));
        }
    }

    private void AddLine(IWpfTextViewLine line, string text, double left, double top)
    {
        if (text.Length == 0)
        {
            return;
        }

        var block = CreateTextBlock(text);
        Canvas.SetLeft(block, left);
        Canvas.SetTop(block, top);
        GetLayer().AddAdornment(AdornmentPositioningBehavior.TextRelative, line.Extent, this, block, null);
    }

    private TextBlock CreateTextBlock(string text)
    {
        var properties = _formatMap.GetTextProperties(_classificationType);
        var source = _view.FormattedLineSource;
        var block = new TextBlock
        {
            Text = text,
            FontFamily = properties.Typeface.FontFamily,
            FontStyle = properties.Typeface.Style,
            FontWeight = properties.Typeface.Weight,
            FontStretch = properties.Typeface.Stretch,
            FontSize = properties.FontRenderingEmSize,
            Foreground = properties.ForegroundBrush,
            Height = source.TextHeightAboveBaseline + source.TextHeightBelowBaseline,
            IsHitTestVisible = false
        };
        TextOptions.SetTextFormattingMode(
            block, source.UseDisplayMode ? TextFormattingMode.Display : TextFormattingMode.Ideal);
        return block;
    }

    private bool ContainsPosition(ITextViewLine line)
    {
        return IsVisible && line.ContainsBufferPosition(_position.GetPoint(line.Snapshot));
    }

    private IAdornmentLayer GetLayer()
    {
        return _view.GetAdornmentLayer(LayerName);
    }

    /// <summary>
    /// タブを、エディターのタブ幅に合わせた空白に置き換える。
    /// </summary>
    private string ExpandTabs(string text)
    {
        if (text.IndexOf('\t') < 0)
        {
            return text;
        }

        var tabSize = _view.Options.GetOptionValue(DefaultOptions.TabSizeOptionId);
        var result = new StringBuilder(text.Length);
        var column = 0;
        foreach (var character in text)
        {
            var width = character == '\t' ? tabSize - (column % tabSize) : 1;
            result.Append(character == '\t' ? new string(' ', width) : character.ToString());
            column = character == '\n' ? 0 : column + width;
        }

        return result.ToString();
    }
}
