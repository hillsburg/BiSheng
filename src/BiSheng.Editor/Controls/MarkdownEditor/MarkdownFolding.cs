using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>以正文大纲为唯一标题来源，折叠从标题末尾到下一同级或更高级标题之前的内容。</summary>
internal sealed class MarkdownFolding
{
    private readonly TextDocument _document;
    private readonly MarkdownDocumentModel _model;
    private bool _dirty;

    internal FoldingManager Manager { get; }

    internal MarkdownFolding(TextEditor editor, MarkdownDocumentModel model)
    {
        _document = editor.Document;
        _model = model;
        Manager = FoldingManager.Install(editor.TextArea);
        model.HeadingsChanged += () => _dirty = true;
        _document.Changed += ExtendSectionEnd;
        // 等 AvalonEdit 更新完旧区间的偏移后再合并新区间，批量替换只需计算一次。
        _document.UpdateFinished += OnUpdateFinished;
        Refresh();
    }

    /// <summary>切换笔记时清空折叠状态，避免相同偏移处的新标题继承上一份文档的折叠。</summary>
    internal void Reset()
    {
        Manager.Clear();
        _dirty = true;
    }

    private void OnUpdateFinished(object? sender, EventArgs e)
    {
        if (_dirty)
        {
            Refresh();
        }
    }

    /// <summary>原生区间不吸收恰好插在右端点的文字。章节末尾续写时，只扩展结束于此处的各级区间。</summary>
    private void ExtendSectionEnd(object? sender, DocumentChangeEventArgs change)
    {
        if (_dirty || change.RemovalLength != 0 || change.InsertionLength == 0)
        {
            return;
        }

        int end = change.Offset + change.InsertionLength;
        if (_document.GetLineByOffset(end).EndOffset != end)
        {
            return;
        }

        foreach (var section in Manager.GetFoldingsContaining(change.Offset))
        {
            if (section.EndOffset == change.Offset)
            {
                section.EndOffset = end;
            }
        }
    }

    /// <summary>反向维护各层最近的标题边界，按起始位置递增提交给 AvalonEdit 以保留已有折叠状态。</summary>
    private void Refresh()
    {
        _dirty = false;
        var sections = new List<NewFolding>(_model.Headings.Count());
        var boundaries = new Stack<MarkdownHeading>(6);
        foreach (var heading in _model.HeadingsInReverse())
        {
            while (boundaries.Count > 0 && boundaries.Peek().Level > heading.Level)
            {
                boundaries.Pop();
            }

            int last = boundaries.Count == 0 ? _document.LineCount : boundaries.Peek().LineNumber - 1;
            if (last > heading.LineNumber)
            {
                int start = _document.GetLineByNumber(heading.LineNumber).EndOffset;
                int end = _document.GetLineByNumber(last).EndOffset;
                sections.Add(new NewFolding(start, end) { Name = " … " });
            }

            // 当前标题已经用过右侧的同级边界。对更早的章节，每一级只需保留最近的一个标题。
            if (boundaries.Count > 0 && boundaries.Peek().Level == heading.Level)
            {
                boundaries.Pop();
            }

            boundaries.Push(heading);
        }

        sections.Reverse();
        Manager.UpdateFoldings(sections, -1);
    }

    /// <summary>搜索选区可能恰好结束于折叠边界，显式展开包含匹配起点的所有层级。</summary>
    internal void Reveal(int offset)
    {
        foreach (var section in Manager.GetFoldingsContaining(offset))
        {
            if (section.IsFolded && section.StartOffset < offset)
            {
                section.IsFolded = false;
            }
        }
    }
}
