using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using TableCell = Markdig.Extensions.Tables.TableCell;
using TableRow = Markdig.Extensions.Tables.TableRow;

namespace BiSheng.Editor.Rendering;

/// <summary>从共享表格模型获取可见行，逐行生成网格，保留原文映射与编辑器的虚拟化。</summary>
internal sealed class MarkdownTableRenderer(MarkdownDocumentModel model, TextEditor editor, MarkdownTheme theme)
    : VisualLineElementGenerator
{
    private MarkdownTheme _theme = theme;
    private MarkdownTablePalette _palette = MarkdownTablePalette.FromTheme(theme);
    private int _currentLine = -1;
    private (MarkdownTables.Row Row, int Index, int Column)? _pendingEdit;

    /// <summary>同步更新表格交互配色，已有列宽布局继续由编辑器按需复用。</summary>
    internal MarkdownTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            _palette = MarkdownTablePalette.FromTheme(value);
        }
    }

    /// <summary>正在编辑的行直接显示源码，离开该行时才把最终内容计入列宽，避免每个按键推动其他列。</summary>
    internal int CurrentLine
    {
        get => _currentLine;
        set
        {
            if (value == _currentLine)
            {
                return;
            }

            _currentLine = value;
            if (_pendingEdit is { } edit)
            {
                _pendingEdit = null;
                ApplyRowEdit(edit.Row, edit.Index, edit.Column);
            }
        }
    }

    // 表头行随上方文字的增删移动。离开笔记后弱键允许整张表的测量结果一并释放。
    private readonly ConditionalWeakTable<DocumentLine, MarkdownTableLayout> _layouts = new();
    private readonly Border _pinnedHeader = new()
    {
        VerticalAlignment = VerticalAlignment.Top,
        BorderThickness = new Thickness(1),
        Visibility = Visibility.Collapsed,
        SnapsToDevicePixels = true
    };
    private MarkdownTables.Row? _pinnedSource;
    private (MarkdownTheme Theme, FontFamily Family, double Size) _pinnedStyle;

    /// <summary>浮动表头位于文字层上方，不参与文档行高计算或增加源码偏移。</summary>
    internal void AttachHeader(TextView view)
    {
        view.InsertLayer(_pinnedHeader, KnownLayer.Text, LayerInsertionPosition.Above);
        view.VisualLinesChanged += (_, _) => UpdateHeader(view);
    }

    /// <summary>整篇替换时 AvalonEdit 可能复用首行对象，新笔记应从表格最左侧开始。</summary>
    internal void ResetDocument()
    {
        _pendingEdit = null;
        _layouts.Clear();
        HideHeader();
    }

    /// <summary>同一源码行内的修改合并为一次测量；光标跨过多列时统一复核该行。</summary>
    internal void UpdateRow(MarkdownTables.Row row, int rowIndex, int column)
    {
        if (CurrentLine == row.Header.LineNumber + rowIndex)
        {
            if (_pendingEdit is { } pending && pending.Column != column)
            {
                column = -1;
            }

            _pendingEdit = (row, rowIndex, column);
            return;
        }

        ApplyRowEdit(row, rowIndex, column);
    }

    /// <summary>未进入过视口的表格由首次绘制按最新内容测量，输入过程中不提前创建布局。</summary>
    private void ApplyRowEdit(MarkdownTables.Row row, int rowIndex, int column)
    {
        if (_layouts.TryGetValue(row.Header, out var layout))
        {
            layout.UpdateRow(row, rowIndex, column);
        }
    }

    private void HideHeader()
    {
        _pinnedHeader.Visibility = Visibility.Collapsed;
        _pinnedHeader.Child = null;
        _pinnedSource = null;
    }

    /// <summary>表格滚过视口上沿时只复用一份表头，编辑本表及表尾离开时让出空间。</summary>
    private void UpdateHeader(TextView view)
    {
        var first = view.VisualLines.FirstOrDefault();
        if (first?.Elements.FirstOrDefault() is not TableRowElement element
            || element.IsHeader && first.VisualTop >= view.ScrollOffset.Y
            || model.Tables.GetRow(first.FirstDocumentLine.LineNumber - 1) is not { } row
            || row.Table.Count < 3 || row.Header.IsDeleted
            || CurrentLine >= row.Header.LineNumber - 1 && CurrentLine < row.Header.LineNumber + row.Table.Count
            || !_layouts.TryGetValue(row.Header, out var layout))
        {
            HideHeader();
            return;
        }

        var scroll = (IScrollInfo)view;
        var style = (Theme, Theme.BaseFontFamily, Theme.BaseFontSize);
        if (_pinnedSource?.Table != row.Table || _pinnedStyle != style)
        {
            _pinnedSource = row;
            _pinnedStyle = style;
            _pinnedHeader.Background = Theme.InlineCodeBackground;
            _pinnedHeader.BorderBrush = Theme.CodeBlockBorder;
            _pinnedHeader.Child = CreateRow(row.Header, row, (TableRow)row.Table[0], layout, false);
        }

        if (_pinnedHeader.Visibility == Visibility.Collapsed)
        {
            _pinnedHeader.Visibility = Visibility.Hidden;
        }
        _pinnedHeader.Measure(new Size(scroll.ViewportWidth, double.PositiveInfinity));
        double height = _pinnedHeader.DesiredSize.Height;
        var last = view.GetVisualLine(row.Header.LineNumber + row.Table.Count);
        double bottom = last == null ? scroll.ViewportHeight : last.VisualTop + last.TextLines[0].Height - view.ScrollOffset.Y;
        _pinnedHeader.Visibility = height > scroll.ViewportHeight / 3 || bottom < height * 2
            ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>编辑行继续显示源码，其他行只有在完整表格内才参与替换。</summary>
    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.Document.GetLineByOffset(startOffset);
        int index = line.LineNumber - 1;
        return line.Offset == startOffset && index != CurrentLine && model.Tables.GetRow(index) != null
            ? startOffset : -1;
    }

    /// <summary>每行生成独立网格，用原始行长度保持选区与复制语义。</summary>
    public override VisualLineElement? ConstructElement(int offset)
    {
        var line = CurrentContext.Document.GetLineByOffset(offset);
        if (model.Tables.GetRow(line.LineNumber - 1) is not { } row)
        {
            return null;
        }

        bool header = row.Cells is { IsHeader: true };
        bool last = ReferenceEquals(row.Cells, row.Table[row.Table.Count - 1]);
        // 表格行自行提供上下留白。最后一行仍保留与下一段正文之间的正常行距。
        CurrentContext.VisualLine.SuppressLineSpacing = !last;
        var frame = new Border
        {
            Background = header ? Theme.InlineCodeBackground : Brushes.Transparent,
            BorderBrush = Theme.CodeBlockBorder,
            BorderThickness = new Thickness(1, header ? 1 : 0, 1, header && !last ? 0 : 1),
            CornerRadius = new CornerRadius(header ? 8 : 0, header ? 8 : 0, last ? 8 : 0, last ? 8 : 0),
            Cursor = Cursors.IBeam,
            SnapsToDevicePixels = true
        };
        // 使用视口宽度绑定，首次排版时视口可能尚未测量，窗口变宽后各行也应保持对齐。
        frame.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth))
        {
            Source = CurrentContext.TextView
        });

        if (row.Cells == null)
        {
            // 对齐语法保留独立的文档行和光标位置，预览时收成表头下方的一条细线。
            frame.Height = 1;
            frame.BorderThickness = new Thickness(0);
            if (row.Table.Count > 1)
            {
                frame.Background = Theme.CodeBlockBorder;
            }
        }
        else
        {
            var layout = _layouts.GetOrCreateValue(row.Header);
            if (layout.Widths.Length != 0 && layout.Widths.Length != row.Cells.Count)
            {
                // 列数变化时旧行可能仍在本次布局中，旧网格继续使用自己的列集合。
                _layouts.Remove(row.Header);
                layout = _layouts.GetOrCreateValue(row.Header);
            }

            layout.Update(row.Table, Theme, VisualTreeHelper.GetDpi(CurrentContext.TextView).PixelsPerDip);
            frame.Child = CreateRow(line, row, row.Cells, layout, last);
            if (!header)
            {
                frame.MouseEnter += (_, _) => frame.Background = _palette.RowHover;
                frame.MouseLeave += (_, _) => frame.Background = Brushes.Transparent;
            }
        }

        return new TableRowElement(line.Length, frame, header);
    }

    /// <summary>各行共用列权重及 Markdown 对齐规则，点击单元格中的文字时定位到对应的 Markdown 源码。</summary>
    private TableRowGrid CreateRow(DocumentLine line, MarkdownTables.Row source, TableRow row,
        MarkdownTableLayout layout, bool last)
    {
        var grid = new TableRowGrid(layout);
        var positions = MarkdownTables.GetCells(model.GetLineState(line.LineNumber - 1));
        var linkColor = row.IsHeader ? _palette.HeaderLink : _palette.BodyLink;
        // 行内单元格数已由 Markdig 规范化，尾部竖线可能产生额外的列定义，不能按定义数建列。
        for (int column = 0; column < row.Count; column++)
        {
            int sourceColumn = column < positions.Count ? positions[column].Start : line.Length;
            var text = new TextBlock
            {
                FontFamily = Theme.BaseFontFamily,
                FontSize = Theme.BaseFontSize,
                FontWeight = row.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = row.IsHeader ? Theme.HeadingColor : Theme.TextColor,
                VerticalAlignment = VerticalAlignment.Top,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = source.Table.ColumnDefinitions.ElementAtOrDefault(column)?.Alignment switch
                {
                    TableColumnAlign.Center => TextAlignment.Center,
                    TableColumnAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                }
            };
            var cell = row[column] as TableCell;
            if (cell != null)
            {
                foreach (var block in cell.OfType<LeafBlock>())
                {
                    if (block.Inline != null)
                    {
                        AppendInlines(text.Inlines, block.Inline, grid, column, linkColor);
                    }
                }
            }

            var border = new Border
            {
                Child = text,
                RenderTransform = layout.Translation,
                Background = Brushes.Transparent
            };
            border.MouseLeftButtonDown += (_, e) =>
            {
                if (!line.IsDeleted && Keyboard.Modifiers == ModifierKeys.None)
                {
                    int offset = GetSourceColumn(text, e.GetPosition(text), cell,
                        model.GetLineState(line.LineNumber - 1).RawText, sourceColumn);
                    editor.CaretOffset = line.Offset + Math.Clamp(offset, 0, line.Length);
                    editor.Focus();
                    editor.TextArea.Caret.BringCaretToView();
                    e.Handled = true;
                }
            };
            grid.Children.Add(border);
        }

        if (last)
        {
            grid.AddScrollBar(Theme.InlineCodeBackground, _palette.ScrollThumb,
                editor.TryFindResource("TableScrollBarTemplate") as ControlTemplate);
        }

        return grid;
    }

    /// <summary>只在点击时沿当前格的可见文字回查源码。WPF 负责换行、对齐和字体宽度，空格子仍使用预留插入点。</summary>
    internal static int GetSourceColumn(TextBlock text, Point point, TableCell? cell, string raw, int fallback)
    {
        if (cell == null || text.GetPositionFromPoint(point, true) is not { } hit)
        {
            return fallback;
        }

        // TextRange 不计入粗体、链接等容器的边界，内嵌的代码标签只占一个占位字符。
        int remaining = new TextRange(text.ContentStart, hit).Text.Length;
        foreach (var leaf in cell.Descendants<LeafInline>())
        {
            string value = MarkdownTables.GetLeafText(leaf);
            int length = leaf is CodeInline ? 1 : value.Length;
            if (length == 0)
            {
                continue;
            }

            if (remaining > length || remaining == length && hit.LogicalDirection == LogicalDirection.Forward)
            {
                remaining -= length;
                continue;
            }

            // 分批解析和增量解析的绝对位置不同，Column 始终相对于当前源码行。
            int start = leaf.Column;
            if (start < 0 || start + leaf.Span.Length > raw.Length)
            {
                return fallback;
            }

            if (leaf is HtmlEntityInline)
            {
                return remaining == 0 ? start : start + leaf.Span.Length;
            }

            if (leaf is CodeInline && hit.Parent is InlineUIContainer { Child: Border { Child: TextBlock code } })
            {
                var inner = code.GetPositionFromPoint(text.TranslatePoint(point, code), true);
                remaining = inner == null ? 0 : new TextRange(code.ContentStart, inner).Text.Length;
            }

            // 仅在本节点内查找，跳过空白、反斜杠和代码围栏，避免重复文字误定位到前一处。
            int prefix = raw.AsSpan(start, leaf.Span.Length).IndexOf(value, StringComparison.Ordinal);
            return prefix < 0 ? fallback : start + prefix + remaining;
        }

        return fallback;
    }

    /// <summary>仅把本地文本与强调样式映射为 WPF 行内元素，不解析 HTML 或加载外部资源。</summary>
    private void AppendInlines(InlineCollection target, ContainerInline container, TableRowGrid grid, int column, Brush linkColor)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount == 2 ? new Bold() : new Italic();
                    AppendInlines(span.Inlines, emphasis, grid, column, linkColor);
                    target.Add(span);
                    break;
                case LinkInline { IsImage: false } link when MarkdownLinkRenderer.GetWebUri(link.Url) is { } uri:
                    var label = CreateLink(uri, linkColor);
                    AppendInlines(label.Inlines, link, grid, column, linkColor);
                    target.Add(label);
                    break;
                case AutolinkInline autoLink when MarkdownLinkRenderer.GetWebUri(autoLink.Url) is { } address:
                    var automatic = CreateLink(address, linkColor);
                    automatic.Inlines.Add(autoLink.Url);
                    target.Add(automatic);
                    break;
                case ContainerInline nested:
                    AppendInlines(target, nested, grid, column, linkColor);
                    break;
                case CodeInline code:
                    var chip = new Border
                    {
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(4, 1, 4, 1),
                        Background = Theme.InlineCodeBackground,
                        Child = new TextBlock
                        {
                            Text = code.Content,
                            FontFamily = Theme.CodeFontFamily,
                            Foreground = Theme.InlineCodeForeground,
                            TextWrapping = TextWrapping.Wrap
                        }
                    };
                    grid.CodeLabels.Add((column, chip));
                    target.Add(new InlineUIContainer(chip) { BaselineAlignment = BaselineAlignment.Center });
                    break;
                case LeafInline leaf:
                    target.Add(MarkdownTables.GetLeafText(leaf));
                    break;
            }
        }
    }

    /// <summary>普通点击仍交给单元格定位源码，只有 Ctrl+单击才发起网页导航。</summary>
    private Span CreateLink(Uri uri, Brush linkColor)
    {
        var link = new Span
        {
            Foreground = linkColor,
            TextDecorations = TextDecorations.Underline,
            ToolTip = $"Ctrl+单击打开 {uri.AbsoluteUri}"
        };
        link.QueryCursor += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Cursor = Cursors.Hand;
                e.Handled = true;
            }
        };
        link.MouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                VisualLineLinkText.Navigate(editor.TextArea.TextView, uri, string.Empty);
            }
        };
        return link;
    }
}

/// <summary>行宽始终限制在编辑区内。各单元格按整表列宽排版，共用水平平移量。</summary>
internal sealed class TableRowGrid : Panel
{
    private ScrollBar? _scrollBar;
    internal MarkdownTableLayout Layout { get; }
    internal List<(int Column, Border Label)> CodeLabels { get; } = new();

    internal TableRowGrid(MarkdownTableLayout layout)
    {
        Layout = layout;
        ClipToBounds = true;
        WeakEventManager<MarkdownTableLayout, EventArgs>.AddHandler(
            layout, nameof(MarkdownTableLayout.ColumnsChanged), OnColumnsChanged);
    }

    /// <summary>列宽变化时复用原有控件。行高变化交给 AvalonEdit 的内嵌控件测量流程处理。</summary>
    private void OnColumnsChanged(object? sender, EventArgs args)
    {
        InvalidateMeasure();
        (Parent as Border)?.InvalidateMeasure();
    }

    /// <summary>只在末行承载滚动条，表头及可见行也能通过 Shift 加滚轮滚动。</summary>
    internal void AddScrollBar(Brush track, Brush thumb, ControlTemplate? template)
    {
        _scrollBar = new ScrollBar
        {
            Orientation = Orientation.Horizontal,
            Focusable = false,
            Cursor = Cursors.Arrow,
            Background = track,
            Foreground = thumb,
            Height = 12,
            Margin = new Thickness(6, 0, 6, 3),
            SmallChange = 32
        };
        if (template != null)
        {
            _scrollBar.Template = template;
        }
        _scrollBar.SetBinding(RangeBase.ValueProperty, new Binding(nameof(MarkdownTableLayout.Offset))
        {
            Source = Layout,
            Mode = BindingMode.TwoWay
        });
        Children.Add(_scrollBar);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Shift && Layout.Overflow > 0)
        {
            Layout.Offset -= e.Delta * 0.5;
            e.Handled = true;
        }
        base.OnPreviewMouseWheel(e);
    }

    /// <summary>长文本增加整行高度。长代码标签按本列剩余宽度折行，避免覆盖右侧数据。</summary>
    protected override Size MeasureOverride(Size constraint)
    {
        // 首次 Arrange 前视口宽度可能为零，等绑定更新后再排版，避免把长文本按每行一个字展开。
        if (constraint.Width <= 0)
        {
            return new Size(0, TextBlock.GetFontSize(this) + 18);
        }

        Layout.Fit(constraint.Width);
        double height = 0;
        foreach (var (column, label) in CodeLabels)
        {
            label.MaxWidth = Math.Max(1, Layout.Widths[column] - 2 * Layout.Padding);
        }

        for (int i = 0; i < Layout.Widths.Length; i++)
        {
            var cell = (Border)Children[i];
            cell.Padding = new Thickness(Layout.Padding, 9, Layout.Padding, 9);
            cell.Measure(new Size(Layout.Widths[i], double.PositiveInfinity));
            height = Math.Max(height, cell.DesiredSize.Height);
        }

        if (_scrollBar != null)
        {
            _scrollBar.Visibility = Layout.Overflow > 0 ? Visibility.Visible : Visibility.Collapsed;
            _scrollBar.Maximum = Layout.Overflow;
            _scrollBar.ViewportSize = constraint.Width;
            _scrollBar.LargeChange = constraint.Width * 0.8;
            _scrollBar.Measure(constraint);
            height += _scrollBar.DesiredSize.Height;
        }

        return new Size(constraint.Width, height);
    }

    /// <summary>单元格的点击区域覆盖整行高度，滚动条单独固定在视口下缘。</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        double barHeight = _scrollBar?.DesiredSize.Height ?? 0;
        double height = Math.Max(0, finalSize.Height - barHeight);
        for (int i = 0; i < Layout.Widths.Length; i++)
        {
            double width = Layout.Widths[i];
            Children[i].Arrange(new Rect(x, 0, width, height));
            x += width;
        }
        _scrollBar?.Arrange(new Rect(0, height, finalSize.Width, barHeight));
        return finalSize;
    }
}

/// <summary>行转换器不能把单元格内部的 Markdown 字符偏移应用到整个表格占位元素。</summary>
internal sealed class TableRowElement(int length, Border frame, bool isHeader) : InlineObjectElement(length, frame)
{
    internal bool IsHeader { get; } = isHeader;
}
