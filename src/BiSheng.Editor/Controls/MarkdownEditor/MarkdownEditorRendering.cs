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
    private ImageRenderer _imageRenderer;
    // 文档行对象会随前方的编辑移动，直接记录行号会重绘错误的行。
    private DocumentLine? _lastCaretLine;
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

        var area = editor.TextArea;
        var view = area.TextView;
        view.LineTransformers.Add(_lineTransformer);
        view.BackgroundRenderers.Add(_backgroundRenderer);
        view.ElementGenerators.Add(_imageRenderer);
        view.ElementGenerators.Add(new SyntaxCollapser(Model));
        view.ElementGenerators.Add(_taskListRenderer);
        area.LeftMargins.Add(_headingMargin);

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
        SyncCaretToLineTransformer();
    }

    /// <summary>更新配色时保留预览缓存和当前选区，统一由控件在应用字体后重绘。</summary>
    internal void SetTheme(MarkdownTheme theme)
    {
        _lineTransformer.SetTheme(theme);
        _backgroundRenderer.SetTheme(theme);
        _imageRenderer.Theme = theme;
        _taskListRenderer.Theme = theme;
        _headingMargin.LabelBrush = theme.HeadingColor;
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
        SyncCaretToLineTransformer();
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
        FinishTextAreaLeftButtonGesture();
    }

    /// <summary>
    /// 光标移动时同步行内标记显隐（当前行保持源码可见）。
    /// 在文本区发起左键操作后保留原布局，避免图片改变行高，让松手位置误命中其他行。
    /// </summary>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (!_isTextAreaLeftButtonGesture)
        {
            SyncCaretToLineTransformer(redrawIfLineChanged: true);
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
        SyncCaretToLineTransformer(redrawIfLineChanged: true);
    }

    /// <summary>
    /// 把光标行列写入 Transformer；跨行时只重绘离开行与进入行——
    /// 行内标记显隐只取决于「是否为光标行」，其余行渲染结果不受影响
    /// </summary>
    private void SyncCaretToLineTransformer(bool redrawIfLineChanged = false)
    {
        var document = _editor.Document;
        int caretOffset = _editor.CaretOffset;
        var clamped = Math.Min(caretOffset, Math.Max(0, document.TextLength));
        var caretLine = document.GetLineByOffset(clamped);

        _lineTransformer.SetCaretPosition(caretLine.LineNumber - 1, caretOffset);

        // 光标行的图片退回源码，才能编辑 () 中的地址；下面的跨行重绘会让图片在离开后恢复
        _imageRenderer.SetCurrentLine(caretLine.LineNumber - 1);

        var previousLine = _lastCaretLine;
        _lastCaretLine = caretLine;

        if (!redrawIfLineChanged || ReferenceEquals(previousLine, caretLine))
        {
            return;
        }

        var textView = _editor.TextArea.TextView;
        if (previousLine != null && !previousLine.IsDeleted)
        {
            textView.Redraw(previousLine);
        }

        textView.Redraw(caretLine);
    }

    /// <summary>
    /// 编辑区之外的行类型变化（新增或删除代码围栏会改变其后所有行）：
    /// AvalonEdit 只重绘被编辑的行，这里补上其余受影响的行。
    /// 延后到 Normal 优先级执行，避免在文档变更事件中改动视图状态，且仍早于下一帧渲染
    /// </summary>
    private void OnLineTypesChanged(int firstLine, int lastLine)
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
