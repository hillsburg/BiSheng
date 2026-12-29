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
    internal sealed record Row(Table Table, TableRow? Cells, DocumentLine Header);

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

    /// <summary>表格结构未变时，向布局层提供新行、表内行号与被编辑的列号（-1 表示复核整行）。</summary>
    internal event Action<Row, int, int>? DataRowChanged;

    /// <summary>单行修改不影响其他行的类型或行号，只更新受影响的表格。</summary>
    internal void UpdateSingleLine(LineState previous, LineState current, DocumentChangeEventArgs change)
    {
        bool wasCandidate = IsCandidate(previous);
        bool isCandidate = IsCandidate(current);
        if (!wasCandidate && !isCandidate)
        {
            return;
        }

        int index = current.LineNumber;
        if (wasCandidate && isCandidate && IsCellEdit(change) && _rows.TryGetValue(index, out var row)
            && row?.Cells is { IsHeader: false } && TryReplaceDataRow(current, row, change))
        {
            return;
        }

        // 修改后的相邻候选行不会换行号。即使本行失去竖线，向两边扩展也能覆盖原表。
        InvalidateRange(index, index, clearAll: false);
    }

    /// <summary>跨行编辑可能移动缓存键，围栏变更也可能影响远处的表格，继续全量失效。</summary>
    internal void InvalidateStructure(DocumentChangeEventArgs change)
    {
        int first = document.GetLineByOffset(change.Offset).LineNumber - 1;
        int last = document.GetLineByOffset(change.Offset + change.InsertionLength).LineNumber - 1;
        InvalidateRange(first, last, clearAll: true);
    }

    /// <summary>重新加载行模型前丢弃旧表格。</summary>
    internal void Reset()
    {
        _rows.Clear();
    }

    /// <summary>移除受影响的候选行，并让编辑区域以外的预览同步刷新。</summary>
    private void InvalidateRange(int first, int last, bool clearAll)
    {
        var (start, end) = ExpandRange(first, last);
        if (clearAll)
        {
            Reset();
        }
        else
        {
            for (int i = start; i <= end; i++)
            {
                _rows.Remove(i);
            }
        }

        if (start < first || end > last)
        {
            RowsChanged?.Invoke(start, end);
        }
    }

    /// <summary>允许标点、输入法提交和单元格内替换。围栏和转义可能改变管道符含义，需要检查整表。</summary>
    private static bool IsCellEdit(DocumentChangeEventArgs change)
    {
        const string structural = "|\\`~\r\n";
        return change.InsertionLength + change.RemovalLength <= 4096
            && !change.InsertedText.Text.AsSpan().ContainsAny(structural)
            && !change.RemovedText.Text.AsSpan().ContainsAny(structural);
    }

    /// <summary>复用原表头和对齐行，让 Markdig 按与完整表格一致的规则处理空单元格与行内样式。</summary>
    private bool TryReplaceDataRow(LineState state, Row previous, DocumentChangeEventArgs change)
    {
        int index = state.LineNumber;
        int tableIndex = index - previous.Header.LineNumber;
        string prefix = GetTablePrefix(previous.Header);
        var parsed = ParseBatch(prefix + state.RawText, 1, out _);
        if (parsed?[1] is not TableRow cells || previous.Cells is not { } oldCells || cells.Count > oldCells.Count)
        {
            return false;
        }

        int parsedCount = cells.Count;
        for (int i = parsedCount; i < oldCells.Count; i++)
        {
            // Markdig 补齐的单元格没有子块，源码中显式留空的格子仍有段落。
            // 若旧行有实际单元格消失，整张表的最大列数可能收缩，必须重新解析。
            if (oldCells[i] is not TableCell { Count: 0 })
            {
                return false;
            }

            cells.Add(new TableCell());
        }

        // 纯文本的源列可直接定位。含转义或代码时允许重新测量该行，避免把文字里的竖线当成列边界。
        int column = -1;
        if (!state.RawText.AsSpan().ContainsAny('\\', '`'))
        {
            int offset = change.Offset - document.GetLineByNumber(index + 1).Offset;
            var positions = GetCells(state);
            // 在首个竖线前插入或删除首段内容，可能使其从外边界变成内部分隔符。
            if (positions.Count == parsedCount && !state.RawText.AsSpan(0, offset).Trim().IsEmpty)
            {
                column = positions.FindIndex(position => offset <= position.End);
            }
        }

        parsed.RemoveAt(1);
        previous.Table[tableIndex] = cells;
        var updated = previous with { Cells = cells };
        _rows[index] = updated;
        DataRowChanged?.Invoke(updated, tableIndex, column);
        return true;
    }

    /// <summary>返回零基行号对应的表格行，排除围栏、普通段落和文档边界外的行。</summary>
    internal Row? GetRow(int index)
    {
        if (index < 0 || index >= document.LineCount || !IsCandidate(index))
        {
            return null;
        }

        if (!_rows.TryGetValue(index, out var row))
        {
            ParseTable(index);
            return _rows[index];
        }

        return row;
    }

    /// <summary>排除代码示例和其他已识别的块级语法，避免仅凭竖线覆盖它们的渲染。</summary>
    private bool IsCandidate(int index) => IsCandidate(model.GetLineState(index));

    private static bool IsCandidate(LineState state)
    {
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
        var table = ParseBatches(header, last - first - 1);
        if (table == null)
        {
            return;
        }

        _rows[first + 1] = new Row(table, null, header);
        for (int i = 0; i < table.Count; i++)
        {
            int number = i == 0 ? first : first + i + 1;
            _rows[number] = new Row(table, (TableRow)table[i], header);
        }
    }

    /// <summary>保留表头和对齐行的原始换行符。只有表头、且文档末尾没有换行时也可直接解析。</summary>
    private string GetTablePrefix(DocumentLine header)
    {
        var separator = header.NextLine;
        return document.GetText(header.Offset, separator.Offset + separator.TotalLength - header.Offset);
    }

    /// <summary>分批限制 Markdig 的行内解析深度。全部成功后再发布，避免前半张表和后半段源码混排。</summary>
    private Table? ParseBatches(DocumentLine header, int dataCount)
    {
        int batchSize = 128;
        string prefix = GetTablePrefix(header);
        if (dataCount == 0)
        {
            return ParseBatch(prefix, 0, out _);
        }

        Table? table = null;
        int offset = 0;
        while (offset < dataCount)
        {
            int count = Math.Min(batchSize, dataCount - offset);
            int firstNumber = header.LineNumber + 2 + offset;
            int start = document.GetLineByNumber(firstNumber).Offset;
            int end = document.GetLineByNumber(firstNumber + count - 1).EndOffset;
            var batch = ParseBatch(prefix + document.GetText(start, end - start), count, out bool exceeded);
            if (exceeded && count > 1)
            {
                // 嵌套计数也受列数和行内标记影响。宽表缩小批次后从原位置重试，后续沿用较小批次。
                batchSize = count / 2;
                continue;
            }

            if (batch == null)
            {
                return null;
            }

            if (table == null)
            {
                table = batch;
            }
            else
            {
                // 跳过重复表头，子行先从原批次摘除，再挂到同一张表。
                while (batch.Count > 1)
                {
                    var row = batch[1];
                    batch.RemoveAt(1);
                    table.Add(row);
                }
            }

            offset += count;
        }

        if (dataCount > batchSize)
        {
            // 其他批次可能有超过表头的列，统一补齐空单元格后各行才能共享列宽。
            table!.NormalizeUsingMaxWidth();
        }

        return table;
    }

    /// <summary>单批仍超过解析器的嵌套限制时回退到源码，避免异常进入 WPF 的布局循环。</summary>
    private static Table? ParseBatch(string text, int dataCount, out bool exceeded)
    {
        exceeded = false;
        MarkdownDocument parsed;
        try
        {
            parsed = Markdown.Parse(text, Pipeline);
        }
        catch (ArgumentException)
        {
            exceeded = true;
            return null;
        }

        if (parsed.Count != 1 || parsed[0] is not Table table || table.Count != dataCount + 1
            || table[0] is not TableRow { IsHeader: true } || table.ColumnDefinitions.Count == 0)
        {
            return null;
        }

        return table;
    }
}
