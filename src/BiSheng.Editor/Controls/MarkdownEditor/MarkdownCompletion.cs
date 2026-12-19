using System.Windows.Input;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>根据文档上下文补齐链接和代码围栏，不干预粘贴、选区替换与代码示例。</summary>
internal sealed class MarkdownCompletion(TextEditor editor, MarkdownDocumentModel model)
{
    private TextAnchor? _openingParenthesis;
    private TextAnchor? _closingParenthesis;

    /// <summary>仅在标签后输入左括号时补齐地址括号。跳过自己插入的右括号，保留普通正文与输入法整段输入。</summary>
    internal void OnTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (e.Handled || editor.IsReadOnly || !editor.TextArea.Selection.IsEmpty || e.Text is not ("(" or ")"))
        {
            return;
        }

        var document = editor.Document;
        int offset = editor.CaretOffset;
        var line = document.GetLineByOffset(offset);
        var state = model.GetLineState(line.LineNumber - 1);
        int column = offset - line.Offset;
        if (state.Type is LineType.CodeBlock or LineType.CodeBlockContent
            || state.InlineMarkers.Any(m => m.Style == InlineStyle.InlineCode
                && column > m.SyntaxStartIndex && column <= m.SyntaxEndIndex))
        {
            return;
        }

        if (e.Text == ")")
        {
            if (_closingParenthesis is { IsDeleted: false } closing && closing.Offset == offset
                && offset < line.EndOffset && document.GetCharAt(offset) == ')' && MaySkipClosing(line, offset))
            {
                _closingParenthesis = null;
                editor.CaretOffset = offset + 1;
                e.Handled = true;
            }

            return;
        }

        var prefix = state.RawText.AsSpan(0, column);
        int bracket = prefix.LastIndexOf('[');
        if (state.Type == LineType.TaskList && column <= LineMarkdownAnalyzer.GetListPrefixLength(state.RawText)
            || bracket < 0 || !prefix.EndsWith("]") || prefix[(bracket + 1)..^1].Contains(']')
            || bracket > 0 && prefix[bracket - 1] == '\\'
            || column < line.Length && !char.IsWhiteSpace(state.RawText[column])
            || !editor.TextArea.ReadOnlySectionProvider.CanInsert(offset))
        {
            return;
        }

        document.Insert(offset, "()");
        _openingParenthesis = document.CreateAnchor(offset);
        _openingParenthesis.MovementType = AnchorMovementType.AfterInsertion;
        _closingParenthesis = document.CreateAnchor(offset + 1);
        _closingParenthesis.MovementType = AnchorMovementType.AfterInsertion;
        editor.CaretOffset = offset + 1;
        e.Handled = true;
    }

    /// <summary>地址内的括号要先配对，例如 a(b) 的右括号不能占用链接自身的结束符。</summary>
    private bool MaySkipClosing(DocumentLine line, int offset)
    {
        if (_openingParenthesis is not { IsDeleted: false } opening || opening.Offset < line.Offset
            || opening.Offset >= offset || editor.Document.GetCharAt(opening.Offset) != '(')
        {
            return false;
        }

        int depth = 0;
        foreach (char value in editor.Document.GetText(opening.Offset, offset - opening.Offset))
        {
            if (value == '(')
            {
                depth++;
            }
            else if (value == ')')
            {
                depth--;
            }
        }

        return depth == 1;
    }

    /// <summary>只补全没有结束标记且下一行没有正文的起始围栏。</summary>
    internal bool CompleteFence(DocumentLine line, LineState state)
    {
        var document = editor.Document;
        if (state.Type == LineType.CodeBlock && editor.TextArea.ReadOnlySectionProvider.CanInsert(line.EndOffset)
            && state.BlockStartLine < 0 && state.BlockEndLine < 0
            && (line.NextLine == null || string.IsNullOrWhiteSpace(model.GetLineState(line.LineNumber).RawText)))
        {
            // 已有正文时让用户自行选择围栏终点，避免提前截断正在包裹的代码。
            string text = state.RawText;
            string indent = text[..(text.Length - text.TrimStart().Length)];
            string newline = TextUtilities.GetNewLineFromDocument(document, line.LineNumber) + indent;
            int start = line.EndOffset;
            document.Insert(start, newline + newline + state.Fence.ClosingMarker);
            editor.CaretOffset = start + newline.Length;
            editor.TextArea.Caret.BringCaretToView();
            return true;
        }

        return false;
    }
}
