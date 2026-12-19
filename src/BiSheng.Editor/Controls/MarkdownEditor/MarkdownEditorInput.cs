using System.Windows.Input;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>处理 Markdown 编辑命令。未接管的按键继续由 AvalonEdit 处理。</summary>
internal sealed class MarkdownEditorInput(TextEditor editor, MarkdownDocumentModel model, Func<bool> pasteImage)
{
    private readonly MarkdownTableEditing _table = new(editor, model);
    internal MarkdownCompletion Completion { get; } = new(editor, model);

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
                return HandleEnter();
            case Key.Tab when modifiers == ModifierKeys.None:
                return _table.Move(previous: false) || IndentListItem();
            case Key.Tab when modifiers == ModifierKeys.Shift:
                return _table.Move(previous: true);
            case Key.Back when editor.SelectionLength == 0:
                return HandleBackspaceDeleteSyntax();
            default:
                return false;
        }
    }

    /// <summary>只在行尾续写，行中拆分和选区替换沿用编辑器的默认行为。</summary>
    private bool HandleEnter()
    {
        if (!editor.TextArea.Selection.IsEmpty)
        {
            return false;
        }

        var document = editor.Document;
        var line = document.GetLineByOffset(editor.CaretOffset);
        if (editor.CaretOffset != line.EndOffset)
        {
            return false;
        }

        // 先按模型过滤，避免把围栏代码中的列表或引用示例当作正文。
        var state = model.GetLineState(line.LineNumber - 1);
        string text = state.RawText;
        if (Completion.CompleteFence(line, state) || _table.Enter(line))
        {
            return true;
        }

        string? nextPrefix;
        if (state.Type == LineType.BlockQuote)
        {
            var quote = LineMarkdownAnalyzer.GetQuotePrefix(text);
            if (quote.ContentStart == text.Length)
            {
                // 空引用每次退出一层，最后一层的行首缩进也一起清除。
                document.Remove(line.Offset + quote.LastMarker, text.Length - quote.LastMarker);
                return true;
            }

            nextPrefix = text[..quote.ContentStart];
        }
        else if (IsList(state.Type) && LineMarkdownAnalyzer.TryGetListPrefixInfo(text, out var prefix))
        {
            if (prefix.PrefixLength == text.Length)
            {
                // 空任务框仍能记录状态，保留它并交给 AvalonEdit 正常换行。
                if (prefix.TaskStateOffset.HasValue)
                {
                    return false;
                }

                document.Remove(line.Offset, line.Length);
                return true;
            }

            nextPrefix = GetNextListPrefix(text, prefix);
            if (nextPrefix == null)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        // 换行与前缀一次插入，撤销时不会留下半个列表项。
        string insertion = TextUtilities.GetNewLineFromDocument(document, line.LineNumber) + nextPrefix;
        int offset = line.EndOffset;
        document.Insert(offset, insertion);
        editor.CaretOffset = offset + insertion.Length;
        editor.TextArea.Caret.BringCaretToView();
        return true;
    }

    /// <summary>沿用列表符号和缩进，任务重置为未完成，序号仅对新行递增。</summary>
    private static string? GetNextListPrefix(string text, ListPrefixInfo prefix)
    {
        if (prefix.TaskStateOffset is int stateOffset)
        {
            return text[..stateOffset] + " ] ";
        }

        if (prefix.OrderedNumber is not string number)
        {
            return text[..prefix.PrefixLength];
        }

        // 解析器的 \d 也能匹配其他文字的数字，自动编号仅处理 Markdown 的 ASCII 数字。
        if (number.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            return null;
        }

        // 逐位进位可保留前导零，也不受整数位宽限制。
        var next = text.AsSpan(0, prefix.PrefixLength).ToArray();
        for (int i = prefix.IndentLength + number.Length - 1; i >= prefix.IndentLength; i--)
        {
            if (next[i] != '9')
            {
                next[i]++;
                return new string(next);
            }

            next[i] = '0';
        }

        return new string(next).Insert(prefix.IndentLength, "1");
    }

    /// <summary>单行 Tab 在列表符号前缩进，避免覆盖选中文字。多行和反向缩进由 AvalonEdit 处理。</summary>
    private bool IndentListItem()
    {
        var area = editor.TextArea;
        if (area.Selection.IsMultiline || area.Selection is RectangleSelection)
        {
            return false;
        }

        var line = editor.Document.GetLineByOffset(editor.CaretOffset);
        if (!IsList(model.GetLineState(line.LineNumber - 1).Type)
            || !area.ReadOnlySectionProvider.CanInsert(line.Offset))
        {
            return false;
        }

        editor.Document.Insert(line.Offset, editor.Options.IndentationString);
        area.Caret.BringCaretToView();
        return true;
    }

    private static bool IsList(LineType type)
    {
        return type is LineType.BulletList or LineType.OrderedList or LineType.TaskList;
    }

    /// <summary>
    /// Backspace 智能删除语法符号：
    /// 光标位于前缀末尾时移除该前缀，嵌套引用只退出最内层。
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

        if (state.Type == LineType.BlockQuote)
        {
            var quote = LineMarkdownAnalyzer.GetQuotePrefix(text);
            if (caretColumn != quote.Length)
            {
                return false;
            }

            doc.Remove(line.Offset + quote.LastMarker, quote.Length - quote.LastMarker);
            return true;
        }

        // 使用正文渲染采用的最终行类型，避免误删代码块中的语法示例。
        int prefixLen = state.Type switch
        {
            LineType.Heading1 or LineType.Heading2 or LineType.Heading3
            or LineType.Heading4 or LineType.Heading5 or LineType.Heading6
                => LineMarkdownAnalyzer.GetHeadingPrefixLength(text),
            LineType.BulletList or LineType.OrderedList or LineType.TaskList
                => LineMarkdownAnalyzer.GetListPrefixLength(text),
            LineType.CodeBlock when !state.Fence.HasInfo => text.Length,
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
