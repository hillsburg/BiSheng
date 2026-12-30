using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>验证真实 WPF 行元素和背景绘图，覆盖源码与预览切换以及代码块局部重绘。</summary>
[Collection("WpfSta")]
public sealed class MarkdownRenderingTests
{
    /// <summary>笔记列表切换或恢复光标不会进入编辑模式。正文焦点变化即使没有移动光标也要刷新预览。</summary>
    [StaFact]
    public void Heading_NoteSwitchAndRestoredCaretStayInPreviewUntilFocused()
    {
        var control = CreateControl("# 工作记录\n正文");
        var editor = control.TextEditor;
        var margin = Assert.Single(editor.TextArea.LeftMargins.OfType<HeadingMargin>());
        Assert.Equal(0, editor.CaretOffset);
        Assert.Equal(-1, margin.CurrentLine);
        Assert.Single(GetLine(editor, 1).Elements.OfType<InlineObjectElement>());

        const string next = "# 下一篇\n### 建议\n正文";
        control.Text = next;
        Assert.Single(GetLine(editor, 1).Elements.OfType<InlineObjectElement>());
        int saved = editor.Document.GetLineByNumber(2).EndOffset;
        editor.CaretOffset = saved;
        Assert.Single(GetLine(editor, 2).Elements.OfType<InlineObjectElement>());
        var first = GetLine(editor, 1);

        editor.SetTextFocus(true);
        Assert.Equal(1, margin.CurrentLine);
        Assert.Empty(GetLine(editor, 2).Elements.OfType<InlineObjectElement>());
        editor.SetTextFocus(false);
        Assert.Equal(-1, margin.CurrentLine);
        Assert.Single(GetLine(editor, 2).Elements.OfType<InlineObjectElement>());
        Assert.Same(first, GetLine(editor, 1));
        Assert.Equal(saved, editor.CaretOffset);
        Assert.Equal(next, control.Text);
        Assert.False(editor.CanUndo);
    }

    /// <summary>首次点击时，焦点先于最终光标位置到达。鼠标松手前不能改变标题前缀的占位。</summary>
    [StaFact]
    public void Heading_FirstClickWaitsForMouseUpBeforeShowingSource()
    {
        var editor = CreateControl("# 工作记录\n正文").TextEditor;
        var preview = GetLine(editor, 1);
        Assert.Single(preview.Elements.OfType<InlineObjectElement>());
        editor.TextArea.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
        });
        editor.SetTextFocus(true);
        editor.CaretOffset = 3;
        Assert.Same(preview, GetLine(editor, 1));
        editor.TextArea.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
        Assert.Empty(GetLine(editor, 1).Elements.OfType<InlineObjectElement>());
        editor.SetTextFocus(false);
        Assert.Single(GetLine(editor, 1).Elements.OfType<InlineObjectElement>());
    }

    /// <summary>焦点转到查找栏等其他控件时，选区内的行内标记也应恢复预览，且不改变原选区。</summary>
    [StaFact]
    public void Inline_LosingTextFocusHidesMarkersAndPreservesSelection()
    {
        var editor = CreateControl("**重点**").TextEditor;
        editor.Select(2, 2);
        Assert.Same(Brushes.Transparent, GetLine(editor, 1).Elements.First().TextRunProperties.ForegroundBrush);
        editor.SetTextFocus(true);
        Assert.NotSame(Brushes.Transparent, GetLine(editor, 1).Elements.First().TextRunProperties.ForegroundBrush);
        editor.SetTextFocus(false);
        Assert.Same(Brushes.Transparent, GetLine(editor, 1).Elements.First().TextRunProperties.ForegroundBrush);
        Assert.Equal("重点", editor.SelectedText);
    }

    /// <summary>光标进入后块标记可直接编辑，离开后恢复预览，原文和撤销栈均保持不变。</summary>
    [StaFact]
    public void Caret_RevealsOnlyCurrentBlockSyntax()
    {
        const string text = "# 标题\n> 引用\n---\n~~~cs\n# 示例\n~~~\n正文";
        var control = CreateControl(text);
        var editor = control.TextEditor;
        editor.SetTextFocus(true);
        var margin = Assert.Single(editor.TextArea.LeftMargins.OfType<HeadingMargin>());
        foreach (int number in new[] { 1, 2, 3, 4, 6 })
        {
            editor.CaretOffset = editor.Document.GetLineByNumber(number).EndOffset;
            Assert.Equal(number - 1, margin.CurrentLine);
            Assert.Empty(GetLine(editor, number).Elements.OfType<InlineObjectElement>());
            editor.CaretOffset = text.Length;
            Assert.Single(GetLine(editor, number).Elements.OfType<InlineObjectElement>());
        }

        Assert.Empty(GetLine(editor, 5).Elements.OfType<InlineObjectElement>());
        Assert.Equal(text, editor.Text);
        Assert.False(editor.CanUndo);
    }

    /// <summary>嵌套标记合并为一个有实际宽度的占位对象，保留末层多余空白。</summary>
    [StaFact]
    public void Quote_GuidesReserveSpaceAndFollowTheme()
    {
        var control = CreateControl("正文\n  > >业绩\n>>  引用\n>>>>>>>>>>>> 引用");
        var editor = control.TextEditor;
        foreach (var theme in new[] { MarkdownTheme.Light, MarkdownTheme.Dark })
        {
            control.Theme = theme;
            foreach (var (number, length, depth) in new[] { (2, 5, 2), (3, 3, 2), (4, 13, 8) })
            {
                var line = GetLine(editor, number);
                var prefix = Assert.Single(line.Elements.OfType<InlineObjectElement>());
                Assert.Equal(length, prefix.DocumentLength);
                var guides = Assert.IsType<StackPanel>(prefix.Element);
                Assert.Equal(depth, guides.Children.Count);
                Assert.All(guides.Children.OfType<Border>(), guide => Assert.Same(theme.QuoteBorderColor, guide.BorderBrush));
                Assert.True(guides.DesiredSize.Width >= depth * 8);
            }
        }
    }

    /// <summary>列表预览只画一个标记并贴合首行基线，切回源码时不再叠画。</summary>
    [StaFact]
    public void List_UsesFirstBaselineAndSuppressesPreviewOnCaretLine()
    {
        var control = CreateControl("正文\n  - 无序列表\n\t100. 有序列表");
        var editor = control.TextEditor;
        var view = editor.TextArea.TextView;
        var renderer = Assert.Single(view.BackgroundRenderers.OfType<LineBackgroundRenderer>());
        var size = new Size(600, 300);
        view.Measure(size);
        view.Arrange(new Rect(size));
        var markers = DrawMarkers();
        Assert.Equal(2, markers.Length);
        for (int i = 0; i < markers.Length; i++)
        {
            var line = GetLine(editor, i + 2);
            var baseline = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.Baseline);
            Assert.Equal(baseline, markers[i].BaselineOrigin.Y, 3);
            Assert.True(markers[i].BaselineOrigin.X > 0);
            Assert.Same(Brushes.Transparent, line.Elements.First().TextRunProperties.ForegroundBrush);
        }

        // 主题替换后重新排版标记，不能复用旧字号的字形。
        var theme = MarkdownTheme.Dark;
        theme.BaseFontSize = 24;
        control.Theme = theme;
        view.Measure(size);
        view.Arrange(new Rect(size));
        Assert.True(DrawMarkers()[0].FontRenderingEmSize > markers[0].FontRenderingEmSize);

        editor.SetTextFocus(true);
        editor.CaretOffset = editor.Document.TextLength;
        view.Measure(size);
        view.Arrange(new Rect(size));
        Assert.Single(DrawMarkers());
        Assert.NotSame(Brushes.Transparent, GetLine(editor, 3).Elements.First().TextRunProperties.ForegroundBrush);

        // 检查交给 WPF 的实际字形位置，避免依赖屏幕截图与系统缩放比例。
        GlyphRun[] DrawMarkers()
        {
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                renderer.Draw(view, context);
            }

            Assert.NotEmpty(view.VisualLines);
            Assert.NotEmpty(drawing.Children);
            return drawing.Children.SelectMany(Flatten).OfType<GlyphRunDrawing>().Select(item => item.GlyphRun).ToArray();
        }

        // 字体回退时 WPF 可能将字形包在子绘图组内。
        static IEnumerable<Drawing> Flatten(Drawing drawing)
        {
            if (drawing is DrawingGroup group)
            {
                return group.Children.SelectMany(Flatten);
            }

            return new[] { drawing };
        }
    }

    /// <summary>标题栏跟随视口与主题，语言别名和附加参数的处理与高亮器一致。</summary>
    [StaFact]
    public void Code_HeaderTracksLanguageThemeAndViewport()
    {
        var control = CreateControl("~~~cs title\nint x;\n~~~\n~~~\n~~~");
        var editor = control.TextEditor;
        var view = editor.TextArea.TextView;
        foreach (var (theme, width) in new[] { (MarkdownTheme.Latte, 480), (MarkdownTheme.Dark, 180) })
        {
            control.Theme = theme;
            var size = new Size(width, 300);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);

            var header = GetHeader(1);
            Assert.Equal("C#", header.LanguageLabel.Text);
            Assert.Equal("纯文本", GetHeader(4).LanguageLabel.Text);
            Assert.Equal(width, header.Width);
            Assert.Same(theme.TextColor, header.CopyButton.Foreground);
            Assert.Same(theme.CodeBlockBorder, header.Separator.Background);
        }

        CodeBlockHeader GetHeader(int number)
        {
            var element = Assert.Single(GetLine(editor, number).Elements.OfType<InlineObjectElement>());
            return Assert.IsType<CodeBlockHeader>(element.Element);
        }
    }

    /// <summary>留白属于整段排版，空行插入点、折行和制表位都应以相同的正文左缘为起点。</summary>
    [StaFact]
    public void Code_PaddingAlignsWrappedLinesTabsAndEmptyCaret()
    {
        var editor = CreateControl("~~~\n\tvalue\n\n" + new string('x', 100) + "\n~~~\n正文").TextEditor;
        var view = editor.TextArea.TextView;
        var size = new Size(220, 420);
        view.Measure(size);
        view.Arrange(new Rect(size));
        var code = GetLine(editor, 2);
        double left = code.GetVisualPosition(0, VisualYPosition.LineTop).X;
        Assert.True(left > 0);
        Assert.Equal(left + editor.Options.IndentationSize * view.WideSpaceWidth,
            code.GetVisualPosition(1, VisualYPosition.LineTop).X, 2);
        Assert.Equal(left, GetLine(editor, 3).GetVisualPosition(0, VisualYPosition.LineTop).X);
        var wrapped = GetLine(editor, 4);
        Assert.True(wrapped.TextLines.Count > 1);
        Assert.All(wrapped.TextLines, line =>
        {
            Assert.Equal(left, line.Start);
            Assert.True(line.Width + left * 2 <= size.Width);
        });
        Assert.Equal(0, GetLine(editor, 6).GetVisualPosition(0, VisualYPosition.LineTop).X);
    }

    /// <summary>长代码块的中间部分跨过整个视口，行间距内也不能出现接缝或额外的圆角。</summary>
    [StaFact]
    public void Code_ScrolledBlockDrawsOneContinuousBackground()
    {
        var control = CreateControl("~~~\n" + string.Concat(Enumerable.Repeat("line\n", 80)) + "~~~");
        var view = control.TextEditor.TextArea.TextView;
        view.LineSpacing = 1.6;
        var scroll = (IScrollInfo)view;
        scroll.CanVerticallyScroll = true;
        var size = new Size(360, 180);
        view.Measure(size);
        view.Arrange(new Rect(size));
        scroll.SetVerticalOffset(300);
        view.Measure(size);
        view.Arrange(new Rect(size));
        Assert.True(view.VisualLines[0].FirstDocumentLine.LineNumber > 1);
        var renderer = Assert.Single(view.BackgroundRenderers.OfType<LineBackgroundRenderer>());
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            renderer.Draw(view, context);
        }

        var background = Assert.IsType<GeometryDrawing>(Assert.Single(drawing.Children));
        var rectangle = Assert.IsType<RectangleGeometry>(background.Geometry);
        Assert.True(rectangle.RadiusY > 0);
        Assert.True(rectangle.Rect.Top + rectangle.RadiusY <= 0);
        Assert.True(rectangle.Rect.Bottom - rectangle.RadiusY >= size.Height);
    }

    /// <summary>直接跳转到多行注释内部时应继承上文，跨围栏则重置；编辑起始行后自动刷新。</summary>
    [StaFact]
    public void Code_HighlightsAcrossLinesAndInvalidatesOnEdits()
    {
        var control = CreateControl("~~~CSharp title\n/* 注释\npublic int x;\n~~~\n~~~cs\npublic int y;\n~~~");
        var editor = control.TextEditor;
        var theme = MarkdownTheme.Dark;
        control.Theme = theme;
        Assert.Same(theme.QuoteTextColor, Foreground(3));
        Assert.Same(theme.LinkColor, Foreground(6));

        // 只修改注释正文时，后续行沿用原来排好的字形。
        var cached = GetLine(editor, 3);
        editor.Document.Insert(editor.Document.GetLineByNumber(2).Offset + 3, "新");
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(cached, GetLine(editor, 3));

        editor.Document.Replace(editor.Document.GetLineByNumber(2).Offset, 2, "//");
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(theme.LinkColor, Foreground(3));

        editor.Document.Replace(3, "CSharp".Length, "unknown");
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(theme.TextColor, Foreground(3));
        Assert.Same(theme.LinkColor, Foreground(6));

        Brush Foreground(int number) => GetLine(editor, number).Elements.First().TextRunProperties.ForegroundBrush;
    }

    /// <summary>重复绘制可复用着色片段，但前文变长时必须按新的绝对偏移生成。</summary>
    [StaFact]
    public void Code_ReusesSectionsOnlyAtTheSameOffset()
    {
        var document = new TextDocument("正文\n~~~cs\npublic int x;\n~~~");
        var model = new MarkdownDocumentModel(document);
        var highlighter = new FencedCodeHighlighter(model);
        var line = document.GetLineByNumber(3);
        var state = model.GetLineState(2);
        var original = highlighter.Highlight(document, line, state)!;
        Assert.Same(original, highlighter.Highlight(document, line, state));
        int offset = original.Sections[0].Offset;

        document.Insert(0, "新增");
        var shifted = highlighter.Highlight(document, line, state)!;
        Assert.NotSame(original, shifted);
        Assert.Equal(offset + 2, shifted.Sections[0].Offset);
        highlighter.Clear();
        Assert.NotSame(shifted, highlighter.Highlight(document, line, state));
    }

    /// <summary>移除两个相邻围栏后，原来的第二段仍是代码，但需要改用第一段的语言。</summary>
    [StaFact]
    public void Code_MergingBlocksUpdatesUneditedLinesAndUndoRestoresLanguage()
    {
        var control = CreateControl("~~~\nplain\n~~~\n~~~cs\npublic int x;\npublic int y;\n~~~");
        var editor = control.TextEditor;
        var theme = MarkdownTheme.Dark;
        control.Theme = theme;
        Assert.Same(theme.TextColor, Foreground(2));
        Assert.Same(theme.LinkColor, Foreground(6));

        editor.Document.Remove(editor.Document.GetLineByNumber(3).Offset, "~~~\n~~~cs\n".Length);
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(theme.TextColor, Foreground(4));
        editor.Undo();
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(theme.LinkColor, Foreground(6));

        // 移除第一个起始围栏后，原闭合行变为起始行，后面的语言声明变为代码正文。
        editor.Document.Remove(0, 3);
        editor.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Same(theme.TextColor, Foreground(6));

        Brush Foreground(int number) => GetLine(editor, number).Elements.First().TextRunProperties.ForegroundBrush;
    }

    /// <summary>常见语言名和扩展名使用内置定义，无标注围栏保持普通代码颜色。</summary>
    [StaFact]
    public void Code_ResolvesBuiltInLanguagesAndUsesPlainTextFallback()
    {
        var theme = MarkdownTheme.Light;
        var control = CreateControl(string.Empty);
        control.Theme = theme;
        var editor = control.TextEditor;
        foreach (var (language, code) in new[]
        {
            ("javascript", "function main() {}"),
            ("Python", "def main():"),
            ("json", "{\"id\": true}"),
            ("c++", "int main() {}"),
            ("sql", "SELECT 1"),
            ("pwsh", "if ($true) {}")
        })
        {
            editor.Text = $"```{language}\n{code}\n```";
            Assert.Contains(GetLine(editor, 2).Elements,
                element => element.TextRunProperties.ForegroundBrush != theme.TextColor);
        }

        editor.Text = "~~~\npublic int x;\n~~~";
        Assert.All(GetLine(editor, 2).Elements,
            element => Assert.Same(theme.TextColor, element.TextRunProperties.ForegroundBrush));
    }

    /// <summary>让控件完成渲染组件注册，测试无需打开应用窗口。</summary>
    private static MarkdownEditorControl CreateControl(string text)
    {
        var control = new MarkdownEditorControl { Text = text };
        control.TextEditor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return control;
    }

    private static VisualLine GetLine(TextEditor editor, int number)
        => editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(number));
}
