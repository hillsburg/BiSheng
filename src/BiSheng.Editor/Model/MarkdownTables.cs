using ICSharpCode.AvalonEdit.Document;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace BiSheng.Editor.Model;

/// <summary>按需解析连续的表格行，让预览、鼠标定位和键盘编辑复用同一份 Markdig 结果。</summary>
internal sealed class MarkdownTables(MarkdownDocumentModel model, TextDocument document)
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables(new PipeTableOptions { RequireHeaderSeparator = true })
        .Build();

    // 分隔行没有对应的 Markdig 行，仍保留一个可定位的视觉行。
    internal sealed record Row(Table Table, TableRow? Cells, DocumentLine Header)
    {
        internal bool NeedsParsing { get; set; }
    }

    /// <summary>列宽估算与预览共用可见文本。链接和图片只取标签，跳过原始 HTML 与目标地址。</summary>
    internal static string GetLeafText(LeafInline inline)
    {
        return inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            HtmlEntityInline entity => entity.Transcoded.ToString(),
            AutolinkInline link => link.Url,
            _ => string.Empty
        };
    }

    /// <summary>按源码划分实际存在的单元格，保留空格位置，跳过转义竖线和行内代码。</summary>
    internal static List<(int Start, int End)> GetCells(LineState state)
    {
        string text = state.RawText;
        var cells = new List<(int Start, int End)>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] != '|' || state.InlineMarkers.Any(marker => marker.Style == InlineStyle.InlineCode
                && i > marker.SyntaxStartIndex && i < marker.SyntaxEndIndex))
            {
                continue;
            }

            if (start != 0 || !text.AsSpan(0, i).Trim().IsEmpty)
            {
                cells.Add((CellStart(start, i), i));
            }

            start = i + 1;
        }

        if (!text.AsSpan(start).Trim().IsEmpty)
        {
            cells.Add((CellStart(start, text.Length), text.Length));
        }

        return cells;

        // 空单元格把插入点放在预留空白之间，非空单元格定位到第一个源字符。
        int CellStart(int left, int right)
        {
            var value = text.AsSpan(left, right - left).TrimStart();
            return value.IsEmpty ? left + (right - left) / 2 : right - value.Length;
        }
    }

    private readonly Dictionary<int, Row?> _rows = new();

    internal event Action<int, int>? RowsChanged;

    /// <summary>普通文字输入仅标记当前数据行，等离开源码行再解析。结构变化才重绘相邻的候选行。</summary>
    internal void Invalidate(object? sender, DocumentChangeEventArgs change)
    {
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
            RowsChanged?.Invoke(start, end);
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

    /// <summary>返回零基行号对应的表格行，排除围栏、普通段落和文档边界外的行。</summary>
    internal Row? GetRow(int index)
    {
        if (index < 0 || index >= document.LineCount || !IsCandidate(index))
        {
            return null;
        }

        if (!_rows.TryGetValue(index, out var row) || row is { NeedsParsing: true })
        {
            ParseTable(index);
        }

        return _rows[index];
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

        while (last + 1 < document.LineCount && IsCandidate(last + 1))
        {
            last++;
        }

        return (first, last);
    }

    /// <summary>依赖 Markdig 处理转义竖线、空单元格和分隔行。行数对不上时保留原文。</summary>
    private void ParseTable(int index)
    {
        _rows.TryGetValue(index, out var previous);
        var (first, last) = ExpandRange(index, index);
        for (int i = first; i <= last; i++)
        {
            _rows[i] = null;
        }

        if (first == last)
        {
            return;
        }

        var header = document.GetLineByNumber(first + 1);
        int start = header.Offset;
        int end = document.GetLineByNumber(last + 1).EndOffset;
        var parsed = Markdown.Parse(document.GetText(start, end - start), Pipeline);
        if (parsed.Count != 1 || parsed[0] is not Table table || table.Count != last - first
            || table[0] is not TableRow { IsHeader: true } || table.ColumnDefinitions.Count == 0)
        {
            return;
        }

        _rows[first + 1] = new Row(table, null, header);
        for (int i = 0; i < table.Count; i++)
        {
            int number = i == 0 ? first : first + i + 1;
            _rows[number] = new Row(table, (TableRow)table[i], header);
        }

        // 输入过程中复用其他行。离开源码行重新解析后，所有可见行需要共享新测量的列宽。
        if (previous is { NeedsParsing: true })
        {
            RowsChanged?.Invoke(first, last);
        }
    }
}
