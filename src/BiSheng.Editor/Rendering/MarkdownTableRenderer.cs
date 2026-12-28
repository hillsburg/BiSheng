using System.Windows;
using System.Windows.Controls;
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
            frame.Child = CreateRow(line, row, row.Cells);
            if (!header)
            {
                frame.MouseEnter += (_, _) => frame.Background = Theme.CodeBlockBackground;
                frame.MouseLeave += (_, _) => frame.Background = Brushes.Transparent;
            }
        }

        return new TableRowElement(line.Length, frame);
    }

    /// <summary>各行共用列权重及 Markdown 对齐规则，单元格点击仍定位到原文中的首字符。</summary>
    private Grid CreateRow(DocumentLine line, MarkdownTables.Row layout, TableRow row)
    {
        var grid = new TableRowGrid();
        var positions = MarkdownTables.GetCells(model.GetLineState(line.LineNumber - 1));
        // 行内单元格数已由 Markdig 规范化，尾部竖线可能产生额外的列定义，不能按定义数建列。
        for (int column = 0; column < row.Count; column++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(layout.ColumnWeights[column], GridUnitType.Star)
            });
            int sourceColumn = column < positions.Count ? positions[column].Start : line.Length;
            var text = new TextBlock
            {
                FontWeight = row.IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = row.IsHeader ? Theme.HeadingColor : Theme.TextColor,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = layout.Table.ColumnDefinitions.ElementAtOrDefault(column)?.Alignment switch
                {
                    TableColumnAlign.Center => TextAlignment.Center,
                    TableColumnAlign.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                }
            };
            if (row[column] is TableCell cell)
            {
                foreach (var block in cell.OfType<LeafBlock>())
                {
                    if (block.Inline != null)
                    {
                        AppendInlines(text.Inlines, block.Inline);
                    }
                }
            }

            var border = new Border
            {
                Child = text,
                Background = Brushes.Transparent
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

        return grid;
    }

    /// <summary>仅把本地文本与强调样式映射为 WPF 行内元素，不解析 HTML 或加载外部资源。</summary>
    private void AppendInlines(InlineCollection target, ContainerInline container)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount == 2 ? new Bold() : new Italic();
                    AppendInlines(span.Inlines, emphasis);
                    target.Add(span);
                    break;
                case ContainerInline nested:
                    AppendInlines(target, nested);
                    break;
                case CodeInline code:
                    target.Add(new Run(code.Content)
                    {
                        FontFamily = Theme.CodeFontFamily,
                        Foreground = Theme.InlineCodeForeground,
                        Background = Theme.InlineCodeBackground
                    });
                    break;
                case LeafInline leaf:
                    target.Add(MarkdownTables.GetLeafText(leaf));
                    break;
            }
        }
    }
}

/// <summary>窗口收窄时先压缩左右留白，按可用宽度为短列保留阅读空间。</summary>
internal sealed class TableRowGrid : Grid
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (ColumnDefinitions.Count > 0)
        {
            // 先为常见的三字表头留出空间，剩余宽度足够时再增加内边距。
            double average = constraint.Width / ColumnDefinitions.Count;
            double labelWidth = TextBlock.GetFontSize(this) * 3;
            double padding = Math.Clamp((average - labelWidth) / 7, Math.Min(3, average / 8), 14);
            double minimum = Math.Min(average, labelWidth + padding * 2);
            for (int i = 0; i < ColumnDefinitions.Count; i++)
            {
                ColumnDefinitions[i].MinWidth = minimum;
                ((Border)Children[i]).Padding = new Thickness(padding, 9, padding, 9);
            }
        }

        return base.MeasureOverride(constraint);
    }
}

/// <summary>行转换器不能把单元格内部的 Markdown 字符偏移应用到整个表格占位元素。</summary>
internal sealed class TableRowElement(int length, Border frame) : InlineObjectElement(length, frame)
{
}
