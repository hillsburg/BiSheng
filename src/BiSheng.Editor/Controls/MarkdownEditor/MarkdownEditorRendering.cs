using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>
/// 管理单个 AvalonEdit 实例的渲染组件及光标行显隐。所有订阅的事件源均随编辑器实例存在，
/// 临时离开可视树时仅结束交互和图片请求，不重复注册渲染组件。
/// </summary>
internal sealed class MarkdownEditorRendering
{
    private readonly TextEditor _editor;
    private readonly MarkdownLineTransformer _lineTransformer;
    private readonly LineBackgroundRenderer _backgroundRenderer;
    private readonly TaskListRenderer _taskListRenderer;
    private readonly HeadingMargin _headingMargin;
    private readonly SyntaxCollapser _syntaxCollapser;
    private readonly MarkdownTableRenderer _tableRenderer;
    private ImageRenderer _imageRenderer;
    // 文档行对象会随前方的编辑移动，直接记录行号会重绘错误的行。
    private DocumentLine? _editingLine;
    private bool _hasTextFocus;
    private bool _isTextAreaLeftButtonGesture;

    /// <summary>渲染、输入与大纲共用同一份解析结果。</summary>
    internal MarkdownDocumentModel Model { get; }

    internal MarkdownEditorRendering(TextEditor editor, MarkdownTheme theme,
        ControlTemplate taskTemplate, IImageResolver? resolver)
    {
        _editor = editor;
        Model = new MarkdownDocumentModel(editor.Document);
        _lineTransformer = new MarkdownLineTransformer(Model, theme);
        _backgroundRenderer = new LineBackgroundRenderer(Model, theme);
        _imageRenderer = new ImageRenderer(Model, theme, resolver);
        _imageRenderer.SetTextEditor(editor);
        _taskListRenderer = new TaskListRenderer(Model, editor, theme, taskTemplate);
        _headingMargin = new HeadingMargin(Model) { LabelBrush = theme.HeadingColor };
        _syntaxCollapser = new SyntaxCollapser(Model) { Theme = theme };
        _tableRenderer = new MarkdownTableRenderer(Model, editor, theme);

        var area = editor.TextArea;
        var view = area.TextView;
        view.LineTransformers.Add(_lineTransformer);
        view.BackgroundRenderers.Add(_backgroundRenderer);
        // 链接整体优先于 AvalonEdit 对裸网址的匹配，避免标签和地址指向不同目标。
        view.ElementGenerators.Insert(0, new MarkdownLinkRenderer(Model));
        view.ElementGenerators.Insert(0, _tableRenderer);
        _tableRenderer.AttachHeader(view);
        view.ElementGenerators.Add(_imageRenderer);
        view.ElementGenerators.Add(_syntaxCollapser);
        view.ElementGenerators.Add(_taskListRenderer);
        area.LeftMargins.Add(_headingMargin);

        // AvalonEdit 在加载笔记时也会设置光标，只有正文自身的键盘焦点表示正在编辑。
        _hasTextFocus = area.IsKeyboardFocused;
        var focusChanged = new KeyboardFocusChangedEventHandler(OnTextFocusChanged);
        area.AddHandler(Keyboard.GotKeyboardFocusEvent, focusChanged, handledEventsToo: true);
        area.AddHandler(Keyboard.LostKeyboardFocusEvent, focusChanged, handledEventsToo: true);
        area.Caret.PositionChanged += OnCaretPositionChanged;
        area.PreviewMouseLeftButtonDown += OnTextAreaMouseLeftButtonDown;
        // AvalonEdit 先完成选区命中并标记事件已处理，随后才能改变光标行的排版。
        area.AddHandler(
            UIElement.MouseLeftButtonUpEvent,
            new MouseButtonEventHandler(OnTextAreaMouseLeftButtonUp),
            handledEventsToo: true);
        area.AddHandler(
            UIElement.LostMouseCaptureEvent,
            new MouseEventHandler(OnTextAreaMouseCaptureLost),
            handledEventsToo: true);
        area.MouseLeave += OnTextAreaMouseLeave;
        Model.LineTypesChanged += OnLineTypesChanged;
        Model.Tables.RowsChanged += ScheduleRedraw;
        Model.Tables.DataRowChanged += _tableRenderer.UpdateRow;
        // 模型已先订阅 Changed，这里读取的是重新配对后的围栏。
        editor.Document.Changed += OnDocumentChanged;
        SyncCaretLine();
    }

    /// <summary>更新配色时保留预览缓存和当前选区，统一由控件在应用字体后重绘。</summary>
    internal void SetTheme(MarkdownTheme theme)
    {
        _lineTransformer.SetTheme(theme);
        _backgroundRenderer.SetTheme(theme);
        _imageRenderer.Theme = theme;
        _taskListRenderer.Theme = theme;
        _headingMargin.LabelBrush = theme.HeadingColor;
        _syntaxCollapser.Theme = theme;
        _tableRenderer.Theme = theme;
    }

    /// <summary>解析器更换后丢弃旧来源的图片缓存，原位替换生成器以保留语法处理顺序。</summary>
    internal void SetImageResolver(IImageResolver? resolver)
    {
        var view = _editor.TextArea.TextView;
        var replacement = new ImageRenderer(Model, _imageRenderer.Theme, resolver);
        replacement.SetTextEditor(_editor);
        _imageRenderer.CancelPending();
        int index = view.ElementGenerators.IndexOf(_imageRenderer);
        view.ElementGenerators[index] = replacement;
        _imageRenderer = replacement;
        SyncCaretLine();
        view.Redraw();
    }

    /// <summary>字号或主题变化后同步重绘标题栏与正文。</summary>
    internal void Redraw()
    {
        _headingMargin.InvalidateVisual();
        _editor.TextArea.TextView.Redraw();
    }

    internal void RefreshImage(string uri) => _imageRenderer.RefreshImage(uri);

    /// <summary>更换正文或卸载时可能收不到鼠标松开事件，不让延迟同步状态跨越笔记。</summary>
    internal void EndInteraction()
    {
        _imageRenderer.CancelPending();
        _lineTransformer.CodeHighlighter.Clear();
        FinishTextAreaLeftButtonGesture();
    }

    /// <summary>正文失焦即恢复预览。鼠标首次点击获得焦点时，沿用选区手势的延迟刷新规则。</summary>
    private void OnTextFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        bool focused = ReferenceEquals(e.NewFocus, _editor.TextArea);
        if (_hasTextFocus == focused)
        {
            return;
        }

        _hasTextFocus = focused;
        if (!focused)
        {
            _isTextAreaLeftButtonGesture = false;
        }

        if (!_isTextAreaLeftButtonGesture)
        {
            SyncCaretLine(redrawIfLineChanged: true);
        }
    }

    /// <summary>预览期间恢复光标不影响排版。拖选时保留原布局，避免图片改变行高导致松手位置误命中。</summary>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_hasTextFocus && !_isTextAreaLeftButtonGesture)
        {
            SyncCaretLine(redrawIfLineChanged: true);
        }
    }

    /// <summary>在 AvalonEdit 或图片控件移动光标之前开始延迟同步。</summary>
    private void OnTextAreaMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isTextAreaLeftButtonGesture = true;
    }

    /// <summary>补做正常松手时尚未完成的光标行同步。</summary>
    private void OnTextAreaMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => FinishTextAreaLeftButtonGesture();

    /// <summary>选区结束或捕获被抢占时恢复显示，处理松手事件未送达文本区的情况。</summary>
    private void OnTextAreaMouseCaptureLost(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, _editor.TextArea) && !_editor.TextArea.IsMouseCaptured)
        {
            FinishTextAreaLeftButtonGesture();
        }
    }

    /// <summary>点击图片等未捕获鼠标的操作移出文本区后，松手事件可能发往其他控件。</summary>
    private void OnTextAreaMouseLeave(object sender, MouseEventArgs e)
    {
        if (!_editor.TextArea.IsMouseCaptured)
        {
            FinishTextAreaLeftButtonGesture();
        }
    }

    /// <summary>结束延迟，按最终光标位置一次性刷新离开行与进入行。</summary>
    private void FinishTextAreaLeftButtonGesture()
    {
        if (!_isTextAreaLeftButtonGesture)
        {
            return;
        }

        _isTextAreaLeftButtonGesture = false;
        SyncCaretLine(redrawIfLineChanged: true);
    }

    /// <summary>
    /// 将编辑行同步给所有渲染器。预览时行号和偏移同时置为 -1，避免行内格式因残留光标偏移而露出源码。
    /// </summary>
    private void SyncCaretLine(bool redrawIfLineChanged = false)
    {
        var document = _editor.Document;
        int caretOffset = _hasTextFocus ? Math.Min(_editor.CaretOffset, document.TextLength) : -1;
        var caretLine = caretOffset >= 0 ? document.GetLineByOffset(caretOffset) : null;

        // 所有前缀与装饰共用同一行号，避免源码和预览标记同时出现。
        int index = caretLine == null ? -1 : caretLine.LineNumber - 1;
        _lineTransformer.SetCaretPosition(index, caretOffset);
        _syntaxCollapser.CurrentLine = index;
        _tableRenderer.CurrentLine = index;
        _backgroundRenderer.SetCurrentLine(index);
        _headingMargin.CurrentLine = index;

        // 光标行的图片退回源码，才能编辑 () 中的地址；下面的跨行重绘会让图片在离开后恢复
        _imageRenderer.SetCurrentLine(index);

        var previousLine = _editingLine;
        _editingLine = caretLine;

        if (!redrawIfLineChanged || ReferenceEquals(previousLine, caretLine))
        {
            return;
        }

        RedrawVisibleLine(previousLine);
        RedrawVisibleLine(caretLine);
    }

    /// <summary>按排版行刷新，避免按文本区间刷新时连带释放上一行末尾的图片或标题。离屏行在滚入时排版。</summary>
    private void RedrawVisibleLine(DocumentLine? line)
    {
        var view = _editor.TextArea.TextView;
        if (line is { IsDeleted: false } && view.GetVisualLine(line.LineNumber) is { } visualLine)
        {
            view.Redraw(visualLine);
        }
    }

    /// <summary>代码语言或多行注释改变时，后续行的 Markdown 类型可能不变，仍需刷新。</summary>
    private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        var document = _editor.Document;
        if (e.Offset == 0 && e.InsertionLength == document.TextLength)
        {
            _tableRenderer.ResetDocument();
        }

        int last = document.GetLineByOffset(e.Offset + e.InsertionLength).LineNumber - 1;
        var state = Model.GetLineState(last);
        if (state.Type == LineType.CodeBlockContent)
        {
            state = Model.GetLineState(state.BlockStartLine);
        }
        else if (state.Type != LineType.CodeBlock || state.BlockStartLine >= 0)
        {
            return;
        }

        int first = document.GetLineByOffset(e.Offset).LineNumber - 1;
        bool singleLine = first == last && first > state.LineNumber
            && e.RemovedText.IndexOfAny(['\r', '\n'], 0, e.RemovalLength) < 0;
        bool refresh = _lineTransformer.CodeHighlighter.Invalidate(document, state, first, singleLine);
        int end = state.BlockEndLine < 0 ? document.LineCount - 1 : state.BlockEndLine - 1;
        if (refresh && last < end)
        {
            ScheduleRedraw(last + 1, end);
        }
    }

    /// <summary>围栏重新配对会使原来属于其他块的代码行继承不同的词法状态。</summary>
    private void OnLineTypesChanged(int firstLine, int lastLine)
    {
        _lineTransformer.CodeHighlighter.Clear();
        // 原开始围栏被吸收到前一个代码块后，后面未改变行类型的内容也要切换语言。
        var tail = Model.GetLineState(lastLine);
        if (tail.Type == LineType.CodeBlockContent)
        {
            var opening = Model.GetLineState(tail.BlockStartLine);
            lastLine = opening.BlockEndLine < 0 ? _editor.Document.LineCount - 1 : opening.BlockEndLine - 1;
        }

        ScheduleRedraw(firstLine, lastLine);
    }

    /// <summary>
    /// 编辑区之外的行类型变化（新增或删除代码围栏会改变其后所有行）：
    /// AvalonEdit 只重绘被编辑的行，这里补上其余受影响的行。
    /// 延后到 Normal 优先级执行，避免在文档变更事件中改动视图状态，且仍早于下一帧渲染
    /// </summary>
    private void ScheduleRedraw(int firstLine, int lastLine)
    {
        _editor.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            var document = _editor.Document;
            int lineCount = document.LineCount;
            if (firstLine >= lineCount)
            {
                return;
            }

            var start = document.GetLineByNumber(firstLine + 1);
            var end = document.GetLineByNumber(Math.Min(lastLine, lineCount - 1) + 1);
            _editor.TextArea.TextView.Redraw(start.Offset, end.EndOffset - start.Offset);
        });
    }
}
