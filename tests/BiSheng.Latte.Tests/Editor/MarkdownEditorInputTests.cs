using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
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
        Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal(0, attempts);
        Assert.Equal("- [ ] 任务", editor.Text);
        editor.IsReadOnly = false;
        Assert.False(input.TryHandleKey(Key.V, ModifierKeys.Control));
        Assert.True(input.TryHandleKey(Key.V, ModifierKeys.Control));
        Assert.Equal(2, attempts);
    }

    /// <summary>续写只插入新行，保留原来的缩进、分隔空白和后续编号，撤销一步还原。</summary>
    [StaFact]
    public void Enter_ContinuesListsAndQuotesWithoutRenumberingFollowingItems()
    {
        var editor = new TextEditor();
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        foreach (var (item, next) in new[]
        {
            ("- 条目", "- "),
            ("  +   内容", "  +   "),
            ("\t* 条目", "\t* "),
            ("  009.  内容", "  010.  "),
            ("99.\t条目", "100.\t"),
            ("99999999999999999999. 条目", "100000000000000000000. "),
            ("> 文字", "> "),
            ("  > >  文字", "  > >  "),
            (">>文字", ">>")
        })
        {
            string original = item + "\n42. 后续";
            editor.Text = original;
            editor.CaretOffset = item.Length;
            Assert.True(input.TryHandleKey(Key.Enter, ModifierKeys.None));
            Assert.Equal(item + "\n" + next + "\n42. 后续", editor.Text);
            Assert.Equal(item.Length + 1 + next.Length, editor.CaretOffset);
            editor.Undo();
            Assert.Equal(original, editor.Text);
        }
    }

    /// <summary>再按一次回车移除空项，嵌套引用仅退出最内层。</summary>
    [StaFact]
    public void Enter_LeavesEmptyListOrOneQuoteLevel()
    {
        var editor = new TextEditor();
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        foreach (var (item, remaining) in new[]
        {
            ("  - 内容", ""),
            ("12. 内容", ""),
            ("  > 内容", ""),
            (">>内容", ">"),
            ("  > > 内容", "  > ")
        })
        {
            string original = "正文\r\n" + item;
            editor.Text = original;
            editor.CaretOffset = original.Length;
            Assert.True(input.TryHandleKey(Key.Enter, ModifierKeys.None));
            string continued = editor.Text;
            Assert.True(input.TryHandleKey(Key.Enter, ModifierKeys.None));
            Assert.Equal(original + "\r\n" + remaining, editor.Text);
            Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
            editor.Undo();
            Assert.Equal(continued, editor.Text);
        }
    }

    /// <summary>围栏代码、行中拆分、替换选区和系统快捷键不触发 Markdown 续写。</summary>
    [StaFact]
    public void Editing_LeavesCodeSelectionsAndOtherShortcutsToAvalonEdit()
    {
        var editor = new TextEditor { Text = "~~~\n- 示例\n> 引用\n~~~\n普通段落\n- 项目" };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        foreach (int index in new[] { 2, 3, 5 })
        {
            editor.CaretOffset = editor.Document.GetLineByNumber(index).EndOffset;
            Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
            Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        }

        editor.CaretOffset = editor.Document.TextLength - 1;
        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        editor.Select(editor.CaretOffset, 1);
        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        editor.Select(editor.Document.TextLength, 0);
        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.Shift));
        Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.Control));
    }

    /// <summary>Tab 缩进整行并保留选区，原生 Shift+Tab 能按同一配置退回。</summary>
    [StaFact]
    public void Tab_IndentsSingleListItemWithoutReplacingText()
    {
        var editor = new TextEditor();
        editor.Options.ConvertTabsToSpaces = true;
        editor.Options.IndentationSize = 2;
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        foreach (string item in new[] { "- 内容", "3. 内容", "* [x] 内容" })
        {
            editor.Text = item;
            editor.Select(item.Length - 2, 2);
            Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
            Assert.Equal("  " + item, editor.Text);
            Assert.Equal("内容", editor.SelectedText);
            Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.Shift));
            EditingCommands.TabBackward.Execute(null, editor.TextArea);
            Assert.Equal(item, editor.Text);
        }

        editor.Options.ConvertTabsToSpaces = false;
        editor.Text = "- 第一项";
        editor.CaretOffset = editor.Document.TextLength;
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal("\t- 第一项", editor.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
        editor.Undo();
        Assert.Equal("- 第一项", editor.Text);
    }

    /// <summary>复用原生批量缩进，选区恰好止于下一行行首时不改动该行。</summary>
    [StaFact]
    public void Tab_MultilineSelectionUsesNativeIndentationAndUndo()
    {
        const string original = "- 第一项\n2. 第二项\n正文";
        var editor = new TextEditor { Text = original };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.Select(0, editor.Document.GetLineByNumber(3).Offset);
        Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        EditingCommands.TabForward.Execute(null, editor.TextArea);
        Assert.Equal("\t- 第一项\n\t2. 第二项\n正文", editor.Text);
        editor.Undo();
        Assert.Equal(original, editor.Text);
    }

    /// <summary>控件重载后连续输入时，每次按键只编辑一次，下一次按键读取更新后的行状态。</summary>
    [StaFact]
    public void Reload_IndentAndContinueOrderedListOncePerKey()
    {
        var control = new MarkdownEditorControl { Text = "正文\n9. 内容" };
        var editor = control.TextEditor;
        editor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        editor.CaretOffset = editor.Document.TextLength;
        using var source = new HwndSource(new HwndSourceParameters(nameof(MarkdownEditorInputTests)));
        foreach (var key in new[] { Key.Tab, Key.Enter })
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            editor.TextArea.RaiseEvent(args);
            Assert.True(args.Handled);
        }

        Assert.Equal("正文\n\t9. 内容\n\t10. ", editor.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
        editor.Undo();
        Assert.Equal("正文\n\t9. 内容", editor.Text);
        editor.Undo();
        Assert.Equal("正文\n9. 内容", editor.Text);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }

    /// <summary>可见前缀允许逐层退出引用，语言名末尾的退格交给编辑器逐字处理。</summary>
    [StaFact]
    public void Backspace_RemovesOneQuoteLevelAndKeepsFenceLanguageEditable()
    {
        var editor = new TextEditor { Text = "  > > 引用\n~~~csharp" };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.CaretOffset = "  > > ".Length;
        Assert.True(input.TryHandleKey(Key.Back, ModifierKeys.None));
        Assert.Equal("  > 引用\n~~~csharp", editor.Text);
        editor.CaretOffset = editor.Document.TextLength;
        Assert.False(input.TryHandleKey(Key.Back, ModifierKeys.None));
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
