using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace BiSheng.Editor.Rendering;

/// <summary>同一张表共用字体度量、列宽和滚动位置。只测量文字，不为屏幕外的行创建控件。</summary>
internal sealed class MarkdownTableLayout : DependencyObject
{
    private Table? _table;
    private (FontFamily Body, FontFamily Code, double Size, double Dpi) _style;
    private bool _tabularDigits;
    private double[] _preferred = [];
    private double[] _minimum = [];
    private readonly record struct CellSize(double Minimum, double Preferred);
    private CellSize[,] _sizes = new CellSize[0, 0];
    private double _viewport = -1;

    /// <summary>列极值变化时通知现存行重新排版，行控件通过弱事件订阅，滚出视口后即可回收。</summary>
    public event EventHandler<EventArgs>? ColumnsChanged;

    internal double[] Widths { get; private set; } = [];
    internal double Padding { get; private set; }
    internal double Overflow { get; private set; }
    internal TranslateTransform Translation { get; } = new();

    // 滚动只平移已排版的单元格，避免拖动滑块时反复测量文字或重建 AvalonEdit 行。
    internal static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        nameof(Offset), typeof(double), typeof(MarkdownTableLayout),
        new PropertyMetadata(0d, (sender, args) =>
        {
            var layout = (MarkdownTableLayout)sender;
            layout.Translation.X = -(double)args.NewValue;
        }));

    public double Offset
    {
        get => (double)GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, Math.Clamp(value, 0, Overflow));
    }

    /// <summary>表格结构、字号、字体或屏幕像素密度变化时重新测量。调节窗口宽度只重新分配空间。</summary>
    internal void Update(Table table, MarkdownTheme theme, double dpi)
    {
        var style = (theme.BaseFontFamily, theme.CodeFontFamily, theme.BaseFontSize, dpi);
        if (ReferenceEquals(_table, table) && _style == style)
        {
            return;
        }

        _table = table;
        if (_style.Body != style.BaseFontFamily)
        {
            _tabularDigits = HasTabularDigits(style.BaseFontFamily);
        }
        _style = style;
        _viewport = -1;
        int count = ((TableRow)table[0]).Count;
        _preferred = new double[count];
        _minimum = new double[count];
        Widths = new double[count];
        _sizes = new CellSize[count, table.Count];
        var cache = new Dictionary<(string, FontWeight, FontStyle, bool), double>();
        for (int r = 0; r < table.Count; r++)
        {
            var row = (TableRow)table[r];
            for (int i = 0; i < row.Count; i++)
            {
                var measured = MeasureCell(row, i, cache);
                _sizes[i, r] = measured;
                _minimum[i] = Math.Max(_minimum[i], measured.Minimum);
                _preferred[i] = Math.Max(_preferred[i], measured.Preferred);
            }
        }
    }

    /// <summary>只测量修改过的单元格。原最大值缩小时仅扫描本列的数值缓存，不再调用字体排版器。</summary>
    internal void UpdateRow(MarkdownTables.Row source, int rowIndex, int column)
    {
        if (!ReferenceEquals(_table, source.Table) || source.Cells is not { } row)
        {
            return;
        }

        bool changed = false;
        int first = column < 0 ? 0 : column;
        int end = column < 0 ? row.Count : column + 1;
        for (int i = first; i < end; i++)
        {
            var old = _sizes[i, rowIndex];
            var size = MeasureCell(row, i, null);
            if (old == size)
            {
                continue;
            }

            _sizes[i, rowIndex] = size;
            double minimum = Math.Max(_minimum[i], size.Minimum);
            double preferred = Math.Max(_preferred[i], size.Preferred);
            if (old.Minimum == minimum && size.Minimum < minimum
                || old.Preferred == preferred && size.Preferred < preferred)
            {
                minimum = 0;
                preferred = 0;
                for (int r = 0; r < source.Table.Count; r++)
                {
                    var cached = _sizes[i, r];
                    minimum = Math.Max(minimum, cached.Minimum);
                    preferred = Math.Max(preferred, cached.Preferred);
                }
            }

            changed |= _minimum[i] != minimum || _preferred[i] != preferred;
            _minimum[i] = minimum;
            _preferred[i] = preferred;
        }

        if (changed)
        {
            _viewport = -1;
            ColumnsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>日期、金额、百分比等短数据作为整体保留。超长文本达到建议列宽上限后交给单元格折行。</summary>
    private CellSize MeasureCell(TableRow row, int index,
        Dictionary<(string, FontWeight, FontStyle, bool), double>? cache)
    {
        double limit = _style.Size * 24;
        double width = 0;
        bool numeric = !row.IsHeader;
        bool hasDigit = false;
        foreach (var leaf in row[index].Descendants<LeafInline>())
        {
            string text = MarkdownTables.GetLeafText(leaf);
            if (text.Length == 0)
            {
                continue;
            }
            if (text.Length > 128)
            {
                width = limit;
                break;
            }

            if (numeric)
            {
                foreach (char value in text)
                {
                    if (char.IsDigit(value))
                    {
                        hasDigit = true;
                    }
                    else if (!" .,，:/-+−()年月日时分秒%％¥￥$€£元".Contains(value))
                    {
                        numeric = false;
                        break;
                    }
                }
            }

            width += MeasureText(leaf, text, row.IsHeader, cache);
            if (width >= limit)
            {
                break;
            }
        }

        // 留出字形取整余量，避免不同 DPI 下最后一个字符被挤到第二行。
        double preferred = Math.Clamp(Math.Ceiling(width) + 2, _style.Size * 2, limit);
        double minimum = numeric && hasDigit && width < limit ? preferred : Math.Min(preferred, _style.Size * 4 + 2);
        return new CellSize(minimum, preferred);
    }

    /// <summary>按与预览一致的字体、强调和代码内边距测量，临时缓存仅在这次解析期间复用。</summary>
    private double MeasureText(LeafInline leaf, string text, bool header,
        Dictionary<(string, FontWeight, FontStyle, bool), double>? cache)
    {
        var weight = header ? FontWeights.SemiBold : FontWeights.Normal;
        var slant = FontStyles.Normal;
        for (var parent = leaf.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is EmphasisInline { DelimiterCount: 2 })
            {
                weight = FontWeights.Bold;
            }
            else if (parent is EmphasisInline)
            {
                slant = FontStyles.Italic;
            }
        }

        bool code = leaf is CodeInline;
        string keyText = cache != null && _tabularDigits && !code
            && weight == FontWeights.Normal && slant == FontStyles.Normal
            ? GetMeasurementKey(text) : text;
        var key = (keyText, weight, slant, code);
        if (cache != null && cache.TryGetValue(key, out double cached))
        {
            return cached;
        }

        var face = new Typeface(code ? _style.Code : _style.Body, slant, weight, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            face, _style.Size, Brushes.Black, _style.Dpi);
        double measured = formatted.WidthIncludingTrailingWhitespace + (code ? 8 : 0);
        if (cache is { Count: < 1024 })
        {
            cache.Add(key, measured);
        }

        return measured;
    }

    /// <summary>仅当正文字体原生提供十个等宽数字时才复用同位数的测量值，比例数字和回退字体逐字测量。</summary>
    private static bool HasTabularDigits(FontFamily family)
    {
        var face = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!face.TryGetGlyphTypeface(out var glyphs) || !glyphs.CharacterToGlyphMap.TryGetValue('0', out ushort zero))
        {
            return false;
        }

        double width = glyphs.AdvanceWidths[zero];
        for (char digit = '1'; digit <= '9'; digit++)
        {
            if (!glyphs.CharacterToGlyphMap.TryGetValue(digit, out ushort glyph) || glyphs.AdvanceWidths[glyph] != width)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>纯整数或空白隔开的尾部编号仅按位数区分，避免重复排版序号列。缓存键不参与显示。</summary>
    private static string GetMeasurementKey(string text)
    {
        int start = text.Length;
        while (start > 0 && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        if (start == text.Length || start > 0 && !char.IsWhiteSpace(text[start - 1]))
        {
            return text;
        }

        return text[..start] + new string('0', text.Length - start);
    }

    /// <summary>先压缩留白，再按各列可折行的宽度分摊空间。总宽度低于可读下限时启用表内滚动。</summary>
    internal void Fit(double viewport)
    {
        if (_viewport == viewport || viewport <= 0 || Widths.Length == 0)
        {
            return;
        }

        _viewport = viewport;
        double minimum = _minimum.Sum();
        double preferred = _preferred.Sum();
        // 临界宽度下每侧最多收紧到 4 像素。已经需要滚动时采用常规间距，方便区分相邻数值。
        double perSide = (viewport - minimum) / (2 * Widths.Length);
        double compact = perSide < 4 ? 9 : Math.Min(perSide, 9);
        Padding = Math.Clamp((viewport - preferred) / (2 * Widths.Length), compact, 14);
        double available = Math.Max(minimum, viewport - 2 * Padding * Widths.Length);
        double flex = preferred - minimum;
        double share = flex > 0 ? Math.Min(1, (available - minimum) / flex) : 0;
        double spare = Math.Max(0, available - preferred) / Widths.Length;
        for (int i = 0; i < Widths.Length; i++)
        {
            Widths[i] = _minimum[i] + Math.Max(0, _preferred[i] - _minimum[i]) * share + spare + 2 * Padding;
        }

        Overflow = perSide < 4 ? minimum + 2 * Padding * Widths.Length - viewport : 0;
        if (Offset > Overflow)
        {
            Offset = Overflow;
        }
    }
}
