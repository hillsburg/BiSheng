using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>只在已识别的表格中接管单光标导航，不覆盖选区，也不将分隔行当作数据。</summary>
internal sealed class MarkdownTableEditing(TextEditor editor, MarkdownDocumentModel model)
{
    /// <summary>在单元格间移动，越过最后一个数据单元格时追加可一次撤销的空行。</summary>
    internal bool Move(bool previous)
    {
        if (!editor.TextArea.Selection.IsEmpty)
        {
            return false;
        }

        var line = editor.Document.GetLineByOffset(editor.CaretOffset);
        int index = line.LineNumber - 1;
        if (model.Tables.GetRow(index) is not { Cells: { } row } table)
        {
            return false;
        }

        var cells = MarkdownTables.GetCells(model.GetLineState(index));
        if (cells.Count == 0)
        {
            return false;
        }

        int current = cells.FindIndex(cell => editor.CaretOffset - line.Offset <= cell.End);
        int next = (current < 0 ? cells.Count - 1 : current) + (previous ? -1 : 1);
        if (next >= 0 && next < cells.Count)
        {
            return Focus(line, cells[next].Start);
        }

        if (previous && row.IsHeader)
        {
            return true;
        }

        int target = index + (previous ? -1 : 1);
        var adjacent = model.Tables.GetRow(target);
        if (adjacent is { Cells: null })
        {
            target += previous ? -1 : 1;
            adjacent = model.Tables.GetRow(target);
        }

        if (adjacent?.Table == table.Table)
        {
            var positions = MarkdownTables.GetCells(model.GetLineState(target));
            if (positions.Count == 0)
            {
                return false;
            }

            return Focus(editor.Document.GetLineByNumber(target + 1),
                previous ? positions[^1].Start : positions[0].Start);
        }

        return !previous && InsertRow(row.IsHeader ? line.NextLine : line, row.Count);
    }

    /// <summary>行尾回车在当前行后插入数据行，表头下方必须保留原有对齐分隔行。</summary>
    internal bool Enter(DocumentLine line)
    {
        var row = model.Tables.GetRow(line.LineNumber - 1)?.Cells;
        if (row == null)
        {
            return false;
        }

        return InsertRow(row.IsHeader ? line.NextLine : line, row.Count);
    }

    private bool InsertRow(DocumentLine after, int columns)
    {
        var document = editor.Document;
        int offset = after.EndOffset;
        if (columns == 0 || !editor.TextArea.ReadOnlySectionProvider.CanInsert(offset))
        {
            return false;
        }

        string newline = TextUtilities.GetNewLineFromDocument(document, after.LineNumber);
        string row = "|" + string.Concat(Enumerable.Repeat("  |", columns));
        document.Insert(offset, newline + row);
        return Focus(document.GetLineByOffset(offset + newline.Length), 2);
    }

    private bool Focus(DocumentLine line, int column)
    {
        editor.CaretOffset = line.Offset + column;
        editor.TextArea.Caret.BringCaretToView();
        return true;
    }
}
