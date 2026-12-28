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
    private double[] _preferred = [];
    private double[] _minimum = [];
    private double _viewport = -1;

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

    /// <summary>表格重解析、字号、字体或屏幕像素密度变化时重新测量。调节窗口宽度只重新分配空间。</summary>
    internal void Update(Table table, MarkdownTheme theme, double dpi)
    {
        var style = (theme.BaseFontFamily, theme.CodeFontFamily, theme.BaseFontSize, dpi);
        if (ReferenceEquals(_table, table) && _style == style)
        {
            return;
        }

        _table = table;
        _style = style;
        _viewport = -1;
        int count = ((TableRow)table[0]).Count;
        _preferred = new double[count];
        _minimum = new double[count];
        Widths = new double[count];
        Array.Fill(_minimum, _style.Size * 2);
        var cache = new Dictionary<(string, FontWeight, FontStyle, bool), double>();
        foreach (TableRow row in table)
        {
            for (int i = 0; i < row.Count; i++)
            {
                var (width, numeric) = MeasureCell(row, i, cache);
                double minimum = numeric ? width : Math.Min(width, _style.Size * 4 + 2);
                _minimum[i] = Math.Max(_minimum[i], minimum);
                _preferred[i] = Math.Max(_preferred[i], Math.Max(_minimum[i], width));
            }
        }
    }

    /// <summary>日期、金额、百分比等短数据作为整体保留。超长文本达到建议列宽上限后交给单元格折行。</summary>
    private (double Width, bool Numeric) MeasureCell(TableRow row, int index,
        Dictionary<(string, FontWeight, FontStyle, bool), double> cache)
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
                return (limit, false);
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
                return (limit, false);
            }
        }

        // 留出字形取整余量，避免不同 DPI 下最后一个字符被挤到第二行。
        return (Math.Ceiling(width) + 2, numeric && hasDigit);
    }

    /// <summary>按与预览一致的字体、强调和代码内边距测量，临时缓存仅在这次解析期间复用。</summary>
    private double MeasureText(LeafInline leaf, string text, bool header,
        Dictionary<(string, FontWeight, FontStyle, bool), double> cache)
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
        var key = (text, weight, slant, code);
        if (cache.TryGetValue(key, out double measured))
        {
            return measured;
        }

        var face = new Typeface(code ? _style.Code : _style.Body, slant, weight, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            face, _style.Size, Brushes.Black, _style.Dpi);
        measured = formatted.WidthIncludingTrailingWhitespace + (code ? 8 : 0);
        if (cache.Count < 1024)
        {
            cache.Add(key, measured);
        }

        return measured;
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
