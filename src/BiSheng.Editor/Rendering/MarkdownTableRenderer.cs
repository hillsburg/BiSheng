using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using Markdig.Extensions.Tables;
using Markdig.Renderers;

namespace BiSheng.Editor.Rendering;

/// <summary>从共享表格模型获取可见行，逐行生成网格，保留原文映射与编辑器的虚拟化。</summary>
internal sealed class MarkdownTableRenderer(MarkdownDocumentModel model, TextEditor editor, MarkdownTheme theme)
    : VisualLineElementGenerator
{
    internal MarkdownTheme Theme { get; set; } = theme;
    internal int CurrentLine { get; set; } = -1;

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
        var positions = MarkdownTables.GetCells(model.GetLineState(line.LineNumber - 1));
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
            int sourceColumn = column < positions.Count ? positions[column].Start : line.Length;
            if (row[column] is TableCell cell)
            {
                renderer.WriteChildren(cell);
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
