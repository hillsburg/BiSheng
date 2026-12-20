using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>通过实际编辑器控件验证任务列表的渲染和 Markdown 编辑。</summary>
[Collection("WpfSta")]
public sealed class MarkdownTaskListTests
{
    /// <summary>在同一个 STA 线程验证重载后的渲染、勾选和键盘编辑，复用编辑器共享的主题资源。</summary>
    [StaFact]
    public void TaskLists_RenderAndEditMarkdown()
    {
        var control = new MarkdownEditorControl();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        VerifyEditorReload(control);
        var editor = control.TextEditor;
        VerifyReadOnlyCopy(editor);
        VerifyResolverChange(control);
        VerifyToggleAndUndo(editor);
        VerifyEditingKeys(editor);
        VerifyThemeAndFontSize(control);
    }

    /// <summary>重新加载应复用原有标题栏和渲染组件，同时应用卸载期间修改的字号。</summary>
    private static void VerifyEditorReload(MarkdownEditorControl control)
    {
        control.Text = "# 工作记录\n### 建议\n- [ ] 任务";
        var area = control.TextEditor.TextArea;
        var view = area.TextView;
        var headingMargin = Assert.Single(area.LeftMargins.OfType<HeadingMargin>());
        var transformers = view.LineTransformers.ToArray();
        var backgrounds = view.BackgroundRenderers.ToArray();
        var generators = view.ElementGenerators.ToArray();

        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        control.EditorFontSize = 20;
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));

        Assert.Same(headingMargin, Assert.Single(area.LeftMargins.OfType<HeadingMargin>()));
        Assert.Equal(transformers, view.LineTransformers);
        Assert.Equal(backgrounds, view.BackgroundRenderers);
        Assert.Equal(generators, view.ElementGenerators);
        Assert.Equal(20, control.TextEditor.FontSize);
    }

    /// <summary>只读模式阻止语法删除，复制仍提供 Markdown 原文和带片段头的 HTML，测试不写系统剪贴板。</summary>
    private static void VerifyReadOnlyCopy(TextEditor editor)
    {
        using var source = new HwndSource(new HwndSourceParameters("ReadOnlyCopy"));
        editor.Text = "# 标题\r\n**正文**";
        editor.IsReadOnly = true;
        editor.CaretOffset = 2;
        PressKey(editor, source, Key.Back, handledByMarkdown: false);
        Assert.StartsWith("# 标题", editor.Text);

        editor.SelectAll();
        var area = editor.TextArea;
        var data = area.Selection.CreateDataObject(area);
        area.RaiseEvent(new DataObjectCopyingEventArgs(data, false));
        Assert.Equal(editor.Text, data.GetText());
        var html = data.GetText(TextDataFormat.Html);
        Assert.Contains("StartFragment:", html);
        Assert.Contains("<h1>标题</h1>", html);
        Assert.Contains("<strong>正文</strong>", html);
        editor.IsReadOnly = false;
    }

    /// <summary>更换解析器时即使光标未移动，当前行也应保持可编辑的图片源码。</summary>
    private static void VerifyResolverChange(MarkdownEditorControl control)
    {
        control.Text = "![图](bisheng://img/示例)\n正文";
        var editor = control.TextEditor;
        editor.CaretOffset = 2;
        var view = editor.TextArea.TextView;
        var generators = view.ElementGenerators;
        var line = editor.Document.GetLineByNumber(1);
        Assert.Single(view.GetOrConstructVisualLine(line).Elements.OfType<InlineObjectElement>());
        editor.SetTextFocus(true);
        int imageIndex = generators.IndexOf(Assert.Single(generators.OfType<ImageRenderer>()));
        control.ImageResolver = new OfflineResolver();
        Assert.Equal(imageIndex, generators.IndexOf(Assert.Single(generators.OfType<ImageRenderer>())));
        Assert.Empty(view.GetOrConstructVisualLine(line).Elements.OfType<InlineObjectElement>());
        editor.CaretOffset = editor.Document.TextLength;
        Assert.Single(view.GetOrConstructVisualLine(line).Elements.OfType<InlineObjectElement>());
        editor.SetTextFocus(false);
        control.ImageResolver = null;
        Assert.Equal(imageIndex, generators.IndexOf(Assert.Single(generators.OfType<ImageRenderer>())));
    }

    /// <summary>只提供离线占位状态，避免测试产生真实下载。</summary>
    private sealed class OfflineResolver : IImageResolver
    {
        public string? ResolveLocalPath(string uri) => null;

        public ImageResolveStatus GetStatus(string uri) => ImageResolveStatus.Unavailable;

        public void RequestDownload(string uri)
        {
        }
    }

    /// <summary>切换状态只改一个字符，保留选区并可撤销；围栏内的示例保持源码。</summary>
    private static void VerifyToggleAndUndo(TextEditor editor)
    {
        editor.Text = "- [ ] 任务\n```\n- [x] 示例\n```";
        editor.Select(6, 2);

        var textView = editor.TextArea.TextView;
        var line = editor.Document.GetLineByNumber(1);
        var visualLine = textView.GetOrConstructVisualLine(line);
        var box = Assert.IsType<CheckBox>(Assert.Single(visualLine.Elements.OfType<InlineObjectElement>()).Element);
        var toggle = Assert.IsAssignableFrom<IToggleProvider>(
            new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle));
        Assert.False(box.IsChecked);

        toggle.Toggle();
        Assert.StartsWith("- [x] 任务\n", editor.Text);
        Assert.Equal(8, editor.CaretOffset);
        Assert.Equal("任务", editor.SelectedText);

        editor.Undo();
        Assert.StartsWith("- [ ] 任务\n", editor.Text);
        editor.Redo();
        Assert.StartsWith("- [x] 任务\n", editor.Text);

        var checkedLine = textView.GetOrConstructVisualLine(line);
        var checkedBox = Assert.IsType<CheckBox>(
            Assert.Single(checkedLine.Elements.OfType<InlineObjectElement>()).Element);
        Assert.Equal(visualLine.Height, checkedLine.Height);
        Assert.True(checkedBox.IsChecked);
        var uncheck = Assert.IsAssignableFrom<IToggleProvider>(
            new CheckBoxAutomationPeer(checkedBox).GetPattern(PatternInterface.Toggle));
        uncheck.Toggle();
        Assert.StartsWith("- [ ] 任务\n", editor.Text);

        var codeLine = textView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(3));
        Assert.DoesNotContain(codeLine.Elements.OfType<InlineObjectElement>(), item => item.Element is CheckBox);
    }

    /// <summary>有正文时续写，空任务项按回车保留，退格仍可移除任务前缀。</summary>
    private static void VerifyEditingKeys(TextEditor editor)
    {
        using var source = new HwndSource(new HwndSourceParameters("MarkdownTaskListTests"));
        editor.Text = "列表\r\n  * [X] 任务";
        editor.CaretOffset = editor.Document.TextLength;

        PressKey(editor, source, Key.Enter);
        Assert.Equal("列表\r\n  * [X] 任务\r\n  * [ ] ", editor.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);

        PressKey(editor, source, Key.Enter, handledByMarkdown: false);
        Assert.StartsWith("列表\r\n  * [X] 任务\r\n  * [ ] \r\n", editor.Text);
        Assert.Equal(4, editor.TextArea.Caret.Line);
        var blankLine = editor.Document.GetLineByNumber(4);
        Assert.True(string.IsNullOrWhiteSpace(editor.Document.GetText(blankLine.Offset, blankLine.Length)));

        editor.CaretOffset = "列表\r\n  * [X] ".Length;
        PressKey(editor, source, Key.Back);
        Assert.StartsWith("列表\r\n任务\r\n  * [ ] \r\n", editor.Text);

        VerifyEmptyTaskEnter(editor, source, "- [ ]", isChecked: false);
        VerifyEmptyTaskEnter(editor, source, "- [x]", isChecked: true);
    }

    /// <summary>验证手输的空任务项换行后仍渲染，光标在下一行，勾选状态保留。</summary>
    private static void VerifyEmptyTaskEnter(TextEditor editor, PresentationSource source, string task, bool isChecked)
    {
        editor.Text = "列表\r\n" + task;
        editor.CaretOffset = editor.Document.TextLength;

        PressKey(editor, source, Key.Enter, handledByMarkdown: false);

        Assert.Equal("列表\r\n" + task + "\r\n", editor.Text);
        Assert.Equal(3, editor.TextArea.Caret.Line);
        Assert.Equal(isChecked, GetCheckbox(editor, 2).IsChecked);
    }

    /// <summary>切换主题和字号后，验证实际模板使用新配色，且勾选状态不改变方框尺寸。</summary>
    private static void VerifyThemeAndFontSize(MarkdownEditorControl control)
    {
        var editor = control.TextEditor;
        editor.Text = "- [ ] 待办\n- [x] 完成";
        double previousWidth = GetCheckbox(editor, 1).Width;

        var theme = MarkdownTheme.Dark;
        theme.BaseFontSize = 24;
        control.Theme = theme;

        var uncheckedBox = GetCheckbox(editor, 1);
        var checkedBox = GetCheckbox(editor, 2);
        Assert.True(uncheckedBox.Width > previousWidth);
        Assert.Equal(uncheckedBox.Width, checkedBox.Width);
        Assert.Equal(uncheckedBox.Height, checkedBox.Height);

        uncheckedBox.ApplyTemplate();
        checkedBox.ApplyTemplate();
        var uncheckedBorder = Assert.IsType<Border>(uncheckedBox.Template.FindName("Box", uncheckedBox));
        var checkedBorder = Assert.IsType<Border>(checkedBox.Template.FindName("Box", checkedBox));
        Assert.Equal(theme.BulletColor, uncheckedBorder.BorderBrush);
        Assert.Equal(theme.LinkColor, checkedBorder.Background);
        var checkMark = Assert.IsAssignableFrom<UIElement>(checkedBox.Template.FindName("CheckMark", checkedBox));
        Assert.Equal(Visibility.Visible, checkMark.Visibility);
    }

    /// <summary>从 AvalonEdit 已排版的行中读取真正用于显示的复选框。</summary>
    private static CheckBox GetCheckbox(TextEditor editor, int lineNumber)
    {
        var line = editor.Document.GetLineByNumber(lineNumber);
        var visualLine = editor.TextArea.TextView.GetOrConstructVisualLine(line);
        return Assert.IsType<CheckBox>(Assert.Single(visualLine.Elements.OfType<InlineObjectElement>()).Element);
    }

    /// <summary>发送预览键盘事件，未拦截的回车执行 AvalonEdit 的默认换行操作。</summary>
    private static void PressKey(TextEditor editor, PresentationSource source, Key key, bool handledByMarkdown = true)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        editor.TextArea.RaiseEvent(args);
        Assert.Equal(handledByMarkdown, args.Handled);
        if (!args.Handled && key == Key.Enter)
        {
            // 直接发预览事件不会继续执行输入绑定，显式调用 OnEnter 使用的文本输入。
            editor.TextArea.PerformTextInput("\n");
        }
    }
}
