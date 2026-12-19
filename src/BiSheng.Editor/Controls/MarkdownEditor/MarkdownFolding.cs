using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>以正文大纲为唯一标题来源，折叠从标题末尾到下一同级或更高级标题之前的内容。</summary>
internal sealed class MarkdownFolding : IDisposable
{
    private readonly TextDocument _document;
    private readonly MarkdownDocumentModel _model;
    private readonly FoldingManager _manager;
    private bool _dirty;

    /// <summary>在编辑器的 UI 线程安装折叠栏，并根据当前大纲建立章节区间。</summary>
    /// <param name="editor">承载正文的编辑器。</param>
    /// <param name="model">与编辑器使用同一文档的 Markdown 模型。</param>
    internal MarkdownFolding(TextEditor editor, MarkdownDocumentModel model)
    {
        _document = editor.Document;
        _model = model;
        _manager = FoldingManager.Install(editor.TextArea);
        model.HeadingsChanged += OnHeadingsChanged;
        _document.Changed += ExtendSectionEnd;
        // 等 AvalonEdit 更新完旧区间的偏移后再合并新区间，批量替换只需计算一次。
        _document.UpdateFinished += OnUpdateFinished;
        Refresh();
    }

    /// <summary>取消文档订阅，在 UI 线程展开全部章节并移除折叠栏及其占位。</summary>
    public void Dispose()
    {
        _model.HeadingsChanged -= OnHeadingsChanged;
        _document.Changed -= ExtendSectionEnd;
        _document.UpdateFinished -= OnUpdateFinished;
        FoldingManager.Uninstall(_manager);
    }

    /// <summary>等文档完成当前批次的修改后再更新章节边界。</summary>
    private void OnHeadingsChanged()
    {
        _dirty = true;
    }

    /// <summary>切换笔记时清空折叠状态，避免相同偏移处的新标题继承上一份文档的折叠。</summary>
    internal void Reset()
    {
        _manager.Clear();
        _dirty = true;
    }

    /// <summary>仅在大纲或文档整体发生变化后重建章节区间。</summary>
    /// <param name="sender">完成更新的文档，可为空，使用已绑定的文档刷新。</param>
    /// <param name="e">文档批量更新结束的事件参数。</param>
    private void OnUpdateFinished(object? sender, EventArgs e)
    {
        if (_dirty)
        {
            Refresh();
        }
    }

    /// <summary>原生区间不吸收恰好插在右端点的文字。章节末尾续写时，只扩展结束于此处的各级区间。</summary>
    /// <param name="sender">发生修改的文档，处理时无需读取，可为空。</param>
    /// <param name="change">本次修改的偏移量及增删字符数。</param>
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

        foreach (var section in _manager.GetFoldingsContaining(change.Offset))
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
                sections.Add(new NewFolding(start, end)
                {
                    Name = " … "
                });
            }

            // 当前标题已经用过右侧的同级边界。对更早的章节，每一级只需保留最近的一个标题。
            if (boundaries.Count > 0 && boundaries.Peek().Level == heading.Level)
            {
                boundaries.Pop();
            }

            boundaries.Push(heading);
        }

        sections.Reverse();
        _manager.UpdateFoldings(sections, -1);
    }

    /// <summary>搜索选区可能恰好结束于折叠边界，显式展开包含匹配起点的所有层级。</summary>
    /// <param name="offset">匹配起点在当前文档中的零基字符偏移量。</param>
    internal void Reveal(int offset)
    {
        foreach (var section in _manager.GetFoldingsContaining(offset))
        {
            if (section.IsFolded && section.StartOffset < offset)
            {
                section.IsFolded = false;
            }
        }
    }
}
