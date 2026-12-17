using System.Windows.Input;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>处理 Markdown 编辑命令。未接管的按键继续由 AvalonEdit 处理。</summary>
internal sealed class MarkdownEditorInput(TextEditor editor, MarkdownDocumentModel model, Func<bool> pasteImage)
{
    /// <summary>只拦截已完成处理的命令，让普通文本粘贴、复制和系统快捷键继续路由。</summary>
    internal void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TryHandleKey(e.Key, Keyboard.Modifiers))
        {
            e.Handled = true;
        }
    }

    /// <summary>只读编辑器不执行写操作，尤其不能在粘贴前创建文件。复制独立走 AvalonEdit 的复制事件。</summary>
    internal bool TryHandleKey(Key key, ModifierKeys modifiers)
    {
        if (editor.IsReadOnly)
        {
            return false;
        }

        switch (key)
        {
            case Key.B when modifiers == ModifierKeys.Control:
                WrapSelection("**");
                return true;
            case Key.I when modifiers == ModifierKeys.Control:
                WrapSelection("*");
                return true;
            case Key.K when modifiers == ModifierKeys.Control:
                InsertLink();
                return true;
            case Key.V when modifiers == ModifierKeys.Control:
                return pasteImage();
            case Key.Enter when modifiers == ModifierKeys.None:
                return HandleTaskListEnter();
            case Key.Back when editor.SelectionLength == 0:
                return HandleBackspaceDeleteSyntax();
            default:
                return false;
        }
    }

    /// <summary>有正文的任务项在行尾回车时续写；只有勾选框时按普通换行处理。</summary>
    private bool HandleTaskListEnter()
    {
        if (editor.SelectionLength != 0)
        {
            return false;
        }

        var document = editor.Document;
        var line = document.GetLineByOffset(editor.CaretOffset);
        var state = model.GetLineState(line.LineNumber - 1);
        if (editor.CaretOffset != line.EndOffset || state.Type != LineType.TaskList
            || !LineMarkdownAnalyzer.TryGetListPrefixInfo(state.RawText, out var prefix)
            || prefix.TaskStateOffset is not int stateOffset)
        {
            return false;
        }

        if (prefix.PrefixLength == line.Length)
        {
            // 单独的勾选框也有意义，交给 AvalonEdit 换行以保留上一行的内容和状态。
            return false;
        }

        // 复用原列表符号和缩进，续写项一律从未完成开始。
        string newLine = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);
        string nextTask = newLine + state.RawText[..stateOffset] + " ] ";
        int offset = line.EndOffset;
        document.Insert(offset, nextTask);
        editor.CaretOffset = offset + nextTask.Length;
        return true;
    }

    /// <summary>
    /// Backspace 智能删除语法符号：
    /// 当光标位于块级语法前缀后方时，一次删除整个前缀
    /// </summary>
    private bool HandleBackspaceDeleteSyntax()
    {
        var doc = editor.Document;
        int caretOffset = editor.CaretOffset;
        if (caretOffset <= 0)
        {
            return false;
        }

        var line = doc.GetLineByOffset(caretOffset);
        var state = model.GetLineState(line.LineNumber - 1);
        string text = state.RawText;
        int caretColumn = caretOffset - line.Offset;

        // 使用正文渲染采用的最终行类型，避免误删代码块中的语法示例。
        int prefixLen = state.Type switch
        {
            LineType.Heading1 or LineType.Heading2 or LineType.Heading3
            or LineType.Heading4 or LineType.Heading5 or LineType.Heading6
                => LineMarkdownAnalyzer.GetHeadingPrefixLength(text),
            LineType.BulletList or LineType.OrderedList or LineType.TaskList
                => LineMarkdownAnalyzer.GetListPrefixLength(text),
            LineType.BlockQuote
                => LineMarkdownAnalyzer.GetBlockQuotePrefixLength(text),
            LineType.CodeBlock => text.Length,
            LineType.HorizontalRule
                => text.TrimEnd().Length,
            _ => 0
        };

        // 光标必须位于前缀末尾（或行尾对于分割线/代码块）
        if (prefixLen > 0 && caretColumn == prefixLen)
        {
            // 删除整个前缀
            doc.Remove(line.Offset, prefixLen);
            return true;
        }

        return false;
    }

    /// <summary>包裹选区，或在空选区插入成对标记并将光标放在中间。</summary>
    private void WrapSelection(string wrapper)
    {
        if (editor.SelectionLength > 0)
        {
            var selectedText = editor.SelectedText;
            editor.Document.Replace(editor.SelectionStart, editor.SelectionLength,
                $"{wrapper}{selectedText}{wrapper}");
        }
        else
        {
            int offset = editor.CaretOffset;
            editor.Document.Insert(offset, $"{wrapper}{wrapper}");
            editor.CaretOffset = offset + wrapper.Length;
        }
    }

    /// <summary>有选区时将其作为链接文字并选中地址占位符。</summary>
    private void InsertLink()
    {
        if (editor.SelectionLength > 0)
        {
            var selectedText = editor.SelectedText;
            int start = editor.SelectionStart;
            editor.Document.Replace(start, editor.SelectionLength,
                $"[{selectedText}](url)");
            editor.Select(start + selectedText.Length + 3, 3);
        }
        else
        {
            int offset = editor.CaretOffset;
            editor.Document.Insert(offset, "[](url)");
            editor.CaretOffset = offset + 1;
        }
    }
}
