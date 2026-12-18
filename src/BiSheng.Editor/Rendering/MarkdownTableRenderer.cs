using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Syntax;

namespace BiSheng.Editor.Rendering;

/// <summary>只解析可见行所在的连续管道表格，保留每一行与原文的映射和编辑器的虚拟化。</summary>
internal sealed class MarkdownTableRenderer(MarkdownDocumentModel model, TextEditor editor, MarkdownTheme theme)
    : VisualLineElementGenerator
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables(new PipeTableOptions { RequireHeaderSeparator = true })
        .UsePreciseSourceLocation()
        .Build();

    // 分隔行没有对应的 Markdig 行，仍保留一个可定位的视觉行。
    private sealed record Row(Table Table, TableRow? Cells)
    {
        internal bool NeedsParsing { get; set; }
    }
    private readonly Dictionary<int, Row?> _rows = new();

    internal MarkdownTheme Theme { get; set; } = theme;
    internal int CurrentLine { get; set; } = -1;

    /// <summary>普通文字输入仅标记当前数据行，等离开源码行再解析。结构变化才重绘相邻的候选行。</summary>
    internal void Invalidate(DocumentChangeEventArgs change, Action<int, int> redraw)
    {
        var document = editor.Document;
        int first = document.GetLineByOffset(change.Offset).LineNumber - 1;
        int last = document.GetLineByOffset(change.Offset + change.InsertionLength).LineNumber - 1;
        if (first == last && IsPlainEdit(change))
        {
            var state = model.GetLineState(first);
            if (!state.RawText.Contains('|'))
            {
                return;
            }

            // 转义符和行内代码会改变竖线的含义，此时仍按结构变化处理。
            if (state.Type == LineType.Normal && !state.RawText.Contains('\\') && !state.RawText.Contains('`')
                && _rows.TryGetValue(first, out var row) && row?.Cells is { IsHeader: false })
            {
                row.NeedsParsing = true;
                return;
            }
        }

        _rows.Clear();
        var (start, end) = ExpandRange(first, last);
        if (start < first || end > last)
        {
            redraw(start, end);
        }
    }

    /// <summary>仅对常见的单字符输入和退格启用快速路径，粘贴、换行和语法编辑保留完整检查。</summary>
    private static bool IsPlainEdit(DocumentChangeEventArgs change)
    {
        if (change.InsertionLength + change.RemovalLength != 1)
        {
            return false;
        }

        char value = change.InsertionLength == 1 ? change.InsertedText.GetCharAt(0) : change.RemovedText.GetCharAt(0);
        return char.IsLetterOrDigit(value);
    }

    /// <summary>编辑行继续显示源码，其他行只有在完整表格内才参与替换。</summary>
    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.Document.GetLineByOffset(startOffset);
        int index = line.LineNumber - 1;
        if (line.Offset != startOffset || index == CurrentLine || !IsCandidate(index))
        {
            return -1;
        }

        if (!_rows.TryGetValue(index, out var row) || row is { NeedsParsing: true })
        {
            ParseTable(index);
        }

        return _rows[index] == null ? -1 : startOffset;
    }

    /// <summary>排除代码示例和其他已识别的块级语法，避免仅凭竖线覆盖它们的渲染。</summary>
    private bool IsCandidate(int index)
    {
        var state = model.GetLineState(index);
        return state.Type == LineType.Normal && state.RawText.Contains('|');
    }

    /// <summary>解析与失效使用相同的连续行边界，确保分隔行删除后上下两部分都恢复为原文。</summary>
    private (int First, int Last) ExpandRange(int first, int last)
    {
        while (first > 0 && IsCandidate(first - 1))
        {
            first--;
        }

        while (last + 1 < editor.Document.LineCount && IsCandidate(last + 1))
        {
            last++;
        }

        return (first, last);
    }

    /// <summary>依赖 Markdig 处理转义竖线、空单元格和分隔行。行数对不上时保留原文。</summary>
    private void ParseTable(int index)
    {
        var document = editor.Document;
        var (first, last) = ExpandRange(index, index);
        for (int i = first; i <= last; i++)
        {
            _rows[i] = null;
        }

        if (first == last)
        {
            return;
        }

        int start = document.GetLineByNumber(first + 1).Offset;
        int end = document.GetLineByNumber(last + 1).EndOffset;
        var parsed = Markdown.Parse(document.GetText(start, end - start), Pipeline);
        if (parsed.Count != 1 || parsed[0] is not Table table || table.Count != last - first
            || table[0] is not TableRow { IsHeader: true } || table.ColumnDefinitions.Count == 0)
        {
            return;
        }

        _rows[first + 1] = new Row(table, null);
        for (int i = 0; i < table.Count; i++)
        {
            int number = i == 0 ? first : first + i + 1;
            _rows[number] = new Row(table, (TableRow)table[i]);
        }
    }

    /// <summary>每行生成独立网格，用原始行长度保持选区与复制语义。</summary>
    public override VisualLineElement? ConstructElement(int offset)
    {
        var line = CurrentContext.Document.GetLineByOffset(offset);
        if (!_rows.TryGetValue(line.LineNumber - 1, out var row) || row == null)
        {
            return null;
        }

        var grid = new Grid
        {
            Background = row.Cells is { IsHeader: true } ? Theme.InlineCodeBackground : Theme.BackgroundColor,
            Cursor = Cursors.IBeam
        };
        // 使用视口宽度绑定，首次排版时视口可能尚未测量，窗口变宽后各行也应保持对齐。
        grid.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding(nameof(FrameworkElement.ActualWidth))
        {
            Source = CurrentContext.TextView
        });

        if (row.Cells == null)
        {
            grid.Height = 3;
            grid.Background = Theme.QuoteBorderColor;
        }
        else
        {
            PopulateRow(grid, line, row.Table, row.Cells);
        }

        return new TableRowElement(line.Length, grid);
    }

    /// <summary>按分隔行对齐单元格。内容仅呈现纯文本，不执行嵌入的 HTML，也不加载外部资源。</summary>
    private void PopulateRow(Grid grid, DocumentLine line, Table table, TableRow row)
    {
        using var output = new StringWriter();
        string source = model.GetLineState(line.LineNumber - 1).RawText;
        var renderer = new HtmlRenderer(output)
        {
            EnableHtmlForBlock = false,
            EnableHtmlForInline = false,
            EnableHtmlEscape = false
        };
        // 行内单元格数已由 Markdig 规范化，尾部竖线可能产生额外的列定义，不能按定义数建列。
        for (int column = 0; column < row.Count; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            output.GetStringBuilder().Clear();
            int sourceColumn = line.Length;
            if (row[column] is TableCell cell)
            {
                renderer.WriteChildren(cell);
                if (cell.FirstOrDefault() is ParagraphBlock paragraph && paragraph.Inline?.FirstChild is { } child)
                {
                    // Markdig 的首个内联节点可能包含分隔符后的空白，点击时直接定位到可编辑文字。
                    sourceColumn = Math.Clamp(child.Column, 0, source.Length);
                    while (sourceColumn < source.Length && char.IsWhiteSpace(source[sourceColumn]))
                    {
                        sourceColumn++;
                    }
                }
            }

            var text = new TextBlock
            {
                Text = output.ToString().Trim(),
                FontWeight = row.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = Theme.TextColor,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = table.ColumnDefinitions.ElementAtOrDefault(column)?.Alignment switch
                {
                    TableColumnAlign.Center => TextAlignment.Center,
                    TableColumnAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                }
            };
            var border = new Border
            {
                Child = text,
                Padding = new Thickness(7, 4, 7, 4),
                BorderThickness = new Thickness(column == 0 ? 1 : 0, row.IsHeader ? 1 : 0, 1, 1),
                BorderBrush = Theme.CodeBlockBorder,
                Background = System.Windows.Media.Brushes.Transparent
            };
            border.MouseLeftButtonDown += (_, e) =>
            {
                if (!line.IsDeleted && Keyboard.Modifiers == ModifierKeys.None)
                {
                    editor.CaretOffset = line.Offset + Math.Clamp(sourceColumn, 0, line.Length);
                    editor.Focus();
                    e.Handled = true;
                }
            };
            Grid.SetColumn(border, column);
            grid.Children.Add(border);
        }
    }
}

/// <summary>行转换器不能把单元格内部的 Markdown 字符偏移应用到整个表格占位元素。</summary>
internal sealed class TableRowElement(int length, Grid grid) : InlineObjectElement(length, grid)
{
}
