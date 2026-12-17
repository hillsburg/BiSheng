using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Model;
using BiSheng.Editor.Rendering;
using ICSharpCode.AvalonEdit;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>直接验证命令分派与控件重载，测试不修改系统键盘或真实剪贴板。</summary>
[Collection("WpfSta")]
public sealed class MarkdownEditorInputTests
{
    /// <summary>强调和链接命令替换一次选区；撤销后保留原文，普通字母不被拦截。</summary>
    [StaFact]
    public void Formatting_HandlesOnlyMatchingShortcutsAndSupportsUndo()
    {
        var editor = new TextEditor();
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        foreach (var (key, expected) in new[]
        {
            (Key.B, "前**文字**后"),
            (Key.I, "前*文字*后"),
            (Key.K, "前[文字](url)后")
        })
        {
            editor.Text = "前文字后";
            editor.Select(1, 2);
            Assert.False(input.TryHandleKey(key, ModifierKeys.None));
            Assert.False(input.TryHandleKey(key, ModifierKeys.Control | ModifierKeys.Shift));
            Assert.True(input.TryHandleKey(key, ModifierKeys.Control));
            Assert.Equal(expected, editor.Text);
            if (key == Key.K)
            {
                Assert.Equal("url", editor.SelectedText);
            }

            editor.Undo();
            Assert.Equal("前文字后", editor.Text);
        }

        editor.Text = string.Empty;
        Assert.True(input.TryHandleKey(Key.B, ModifierKeys.Control));
        Assert.Equal("****", editor.Text);
        Assert.Equal(2, editor.CaretOffset);
    }

    /// <summary>只读状态不访问图片来源，普通文本粘贴应交回 AvalonEdit。</summary>
    [StaFact]
    public void ReadOnly_BlocksEditsBeforeClipboardAccess()
    {
        var editor = new TextEditor { Text = "- [ ] 任务", IsReadOnly = true };
        editor.CaretOffset = editor.Document.TextLength;
        int attempts = 0;
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () =>
        {
            attempts++;
            return attempts == 2;
        });

        foreach (var key in new[] { Key.B, Key.I, Key.K, Key.V })
        {
            Assert.False(input.TryHandleKey(key, ModifierKeys.Control));
        }

        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        Assert.Equal(0, attempts);
        Assert.Equal("- [ ] 任务", editor.Text);
        editor.IsReadOnly = false;
        Assert.False(input.TryHandleKey(Key.V, ModifierKeys.Control));
        Assert.True(input.TryHandleKey(Key.V, ModifierKeys.Control));
        Assert.Equal(2, attempts);
    }

    /// <summary>退格使用正文模型的围栏上下文，只删除真正的标题前缀。</summary>
    [StaFact]
    public void Backspace_PreservesHeadingSyntaxInsideFence()
    {
        var editor = new TextEditor { Text = "~~~\n## 示例\n~~~\n## 标题" };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.CaretOffset = editor.Document.GetLineByNumber(2).Offset + 3;
        Assert.False(input.TryHandleKey(Key.Back, ModifierKeys.None));
        editor.CaretOffset = editor.Document.GetLineByNumber(4).Offset + 3;
        Assert.True(input.TryHandleKey(Key.Back, ModifierKeys.None));
        Assert.Equal("~~~\n## 示例\n~~~\n标题", editor.Text);
    }

    /// <summary>模板部件只绑定一次，重复加载后卸载仍能恢复原来的透明度。</summary>
    [StaFact]
    public void ScrollBar_UnloadRestoresTemplateOpacity()
    {
        var control = new MarkdownEditorControl();
        var editor = control.TextEditor;
        editor.ApplyTemplate();
        var viewer = Assert.IsType<ScrollViewer>(editor.Template.FindName("PART_ScrollViewer", editor));
        viewer.ApplyTemplate();
        var bar = Assert.IsType<ScrollBar>(viewer.Template.FindName("PART_VerticalScrollBar", viewer));
        bar.Opacity = 0.6;

        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(0, bar.Opacity);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Assert.Equal(0.6, bar.Opacity);
    }

    /// <summary>模板反复卸载和装载时保持单个标题栏，正文修改只向宿主通知一次。</summary>
    [StaFact]
    public void Reload_KeepsOneHeadingSubscription()
    {
        var control = new MarkdownEditorControl { Text = "# 旧标题" };
        control.TextEditor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        var area = control.TextEditor.TextArea;
        var margin = Assert.Single(area.LeftMargins.OfType<HeadingMargin>());
        int changes = 0;
        control.HeadingsChanged += () => changes++;
        for (int i = 0; i < 10; i++)
        {
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        }

        control.TextEditor.Document.Replace(2, 1, "新");
        Assert.Equal(1, changes);
        Assert.Equal("新标题", Assert.Single(control.Headings).Title);
        Assert.Same(margin, Assert.Single(area.LeftMargins.OfType<HeadingMargin>()));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }
}
