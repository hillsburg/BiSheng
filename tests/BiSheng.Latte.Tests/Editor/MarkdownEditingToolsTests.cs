using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using BiSheng.Editor.Controls.MarkdownEditor;
using BiSheng.Editor.Model;
using BiSheng.Latte.Models;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;

namespace BiSheng.Latte.Tests.Editor;

/// <summary>在真实 AvalonEdit 控件上测试文档操作、折叠和按键，不依赖系统剪贴板或模拟键盘。</summary>
[Collection("WpfSta")]
public sealed class MarkdownEditingToolsTests
{
    /// <summary>新配置及旧版外观文件默认关闭标题折叠，显式启用后可随配置保存和恢复。</summary>
    [Fact]
    public void Fold_SettingsDefaultOffAndRoundTrip()
    {
        Assert.False(new AppearanceSettings().EnableHeadingFolding);
        var settings = JsonSerializer.Deserialize<AppearanceSettings>("{}")!;
        Assert.False(settings.EnableHeadingFolding);
        settings.EnableHeadingFolding = true;
        var json = JsonSerializer.Serialize(settings);
        Assert.True(JsonSerializer.Deserialize<AppearanceSettings>(json)!.EnableHeadingFolding);
    }

    /// <summary>关闭折叠时展开正文并释放左侧空间，重新启用时使用最新大纲且不重复安装。</summary>
    [StaFact]
    public void Fold_TogglePreservesDocumentOutlineAndSearch()
    {
        const string text = "# 标题\n正文";
        var control = Create(text);
        var editor = control.TextEditor;
        var area = editor.TextArea;
        Assert.False(control.EnableHeadingFolding);
        Assert.Empty(area.LeftMargins.OfType<FoldingMargin>());
        Assert.Null(area.TextView.Services.GetService(typeof(FoldingManager)));
        Assert.Single(control.Headings);

        control.EnableHeadingFolding = true;
        var manager = GetManager(editor);
        var section = Assert.Single(manager.AllFoldings);
        section.IsFolded = true;
        control.EnableHeadingFolding = true;
        Assert.True(section.IsFolded);
        Assert.Same(manager, GetManager(editor));

        control.EnableHeadingFolding = false;
        Assert.False(section.IsFolded);
        Assert.Empty(area.LeftMargins.OfType<FoldingMargin>());
        Assert.Null(area.TextView.Services.GetService(typeof(FoldingManager)));
        Assert.Equal(text, editor.Text);
        Assert.False(editor.CanUndo);

        editor.Document.Insert(editor.Document.TextLength, "\n## 子节\n目标");
        Assert.Equal(2, control.Headings.Count());
        Assert.Empty(manager.AllFoldings);
        control.FindBar.Open(false);
        control.FindBar.Query.Text = "目标";
        Assert.Equal("目标", editor.SelectedText);

        control.EnableHeadingFolding = true;
        Assert.Single(area.LeftMargins.OfType<FoldingMargin>());
        var sections = GetManager(editor).AllFoldings.ToArray();
        Assert.Equal(2, sections.Length);
        Assert.All(sections, item => Assert.False(item.IsFolded));
        Assert.True(editor.CanUndo);
        sections[0].IsFolded = true;
        control.FindBar.Query.Text = "正文";
        Assert.False(sections[0].IsFolded);
        Assert.Equal("正文", editor.SelectedText);
    }

    /// <summary>只折叠非空章节，跳过围栏内标题，查找命中能展开父子两级。</summary>
    [StaFact]
    public void Fold_SectionsRespectLevelsAndSearchRevealsNestedMatch()
    {
        const string text = "# 一\n## 二\n~~~\n# 示例\n~~~\n目标\n# 三\n# 四";
        var control = Create(text);
        control.EnableHeadingFolding = true;
        var editor = control.TextEditor;
        var manager = GetManager(editor);
        var sections = manager.AllFoldings.ToArray();
        Assert.Equal(2, sections.Length);
        Assert.Equal(text.IndexOf('\n'), sections[0].StartOffset);
        Assert.Equal(text.IndexOf("\n# 三", StringComparison.Ordinal), sections[0].EndOffset);
        Assert.Equal(sections[0].EndOffset, sections[1].EndOffset);
        sections[1].IsFolded = true;
        sections[0].IsFolded = true;
        var line = editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1));
        Assert.Equal(6, line.LastDocumentLine.LineNumber);

        control.FindBar.Open(false);
        control.FindBar.Query.Text = "目标";
        Assert.Equal("目标", editor.SelectedText);
        Assert.All(manager.AllFoldings, section => Assert.False(section.IsFolded));
        Assert.Equal(text, editor.Text);
        Assert.False(editor.CanUndo);
    }

    /// <summary>结构调整、普通行末尾输入和切换笔记后，折叠边界都与新文档一致。</summary>
    [StaFact]
    public void Fold_UpdatesOnEditsAndResetsOnNoteChange()
    {
        var control = Create("# A\n正文");
        control.EnableHeadingFolding = true;
        var editor = control.TextEditor;
        var manager = GetManager(editor);
        editor.Document.Insert(editor.Document.TextLength, "新增");
        Assert.Equal(editor.Document.TextLength, Assert.Single(manager.AllFoldings).EndOffset);
        editor.Document.Insert(editor.Document.TextLength, "\n## 子节\n内容");
        Assert.Equal(2, manager.AllFoldings.Count());
        editor.Document.Remove(0, 2);
        Assert.Single(manager.AllFoldings).IsFolded = true;
        control.Text = "# B\n另一篇笔记";
        Assert.False(Assert.Single(manager.AllFoldings).IsFolded);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Same(manager, GetManager(editor));
        Assert.Single(editor.TextArea.LeftMargins.OfType<FoldingMargin>());
    }

    /// <summary>选区初值、区分大小写、循环定位和全局搜索快捷键相互独立。</summary>
    [StaFact]
    public void Find_CyclesWithCaseAndRespectsGlobalSearch()
    {
        var control = Create("ABC abc abc");
        var editor = control.TextEditor;
        editor.Select(4, 3);
        var bar = control.FindBar;
        Assert.False(bar.HandleKey(Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.True(bar.HandleKey(Key.F, ModifierKeys.Control));
        Assert.Equal("abc", bar.Query.Text);
        Assert.Equal("2 / 3", bar.Counter.Text);
        bar.CaseSensitive.IsChecked = true;
        Assert.Equal("1 / 2", bar.Counter.Text);
        Assert.True(bar.HandleKey(Key.F3, ModifierKeys.Shift));
        Assert.Equal(8, editor.SelectionStart);
        Assert.True(bar.HandleKey(Key.F3, ModifierKeys.None));
        Assert.Equal(4, editor.SelectionStart);
        Assert.True(bar.HandleKey(Key.Escape, ModifierKeys.None));
        Assert.Equal(Visibility.Collapsed, bar.Visibility);
    }

    /// <summary>混用多种换行符和重叠候选，每次编辑后逐一核对导航位置，防止局部更新遗漏或重复匹配。</summary>
    [StaFact]
    public void Find_IncrementalMatchesAgreeWithFullSearch()
    {
        var control = Create("aaaAA\raa\nAA\r\naaaaa\nAA");
        var editor = control.TextEditor;
        var document = editor.Document;
        var bar = control.FindBar;
        bar.Open(false);
        bar.Query.Text = "aa";
        using (document.RunUpdate())
        {
            document.Insert(0, "aa\n");
            document.Insert(document.TextLength, "aa");
        }

        CheckPositions();
        editor.Undo();
        CheckPositions();

        var random = new Random(713);
        string[] snippets = ["a", "A", "aa", "b", "\r", "\n", "\r\n", "a\na", "aa\r\nAA", ""];
        for (int step = 0; step < 100; step++)
        {
            if (step == 50)
            {
                bar.CaseSensitive.IsChecked = true;
            }

            int offset = random.Next(document.TextLength + 1);
            int removal = random.Next(Math.Min(5, document.TextLength - offset) + 1);
            string insertion = snippets[random.Next(snippets.Length)];
            if (removal != 0 || insertion.Length != 0)
            {
                document.Replace(offset, removal, insertion);
                CheckPositions();
            }
        }

        // 从文首按非重叠规则搜索，独立验证匹配数量和偏移。
        void CheckPositions()
        {
            var comparison = bar.CaseSensitive.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            string source = document.Text;
            editor.Select(0, 0);
            int count = 0;
            int offset = 0;
            while ((offset = source.IndexOf("aa", offset, comparison)) >= 0)
            {
                bar.Move(false);
                Assert.Equal(offset, editor.SelectionStart);
                Assert.Equal(2, editor.SelectionLength);
                offset += 2;
                count++;
            }

            Assert.Equal(count == 0 ? "0 处" : $"{count} / {count}", bar.Counter.Text);
        }
    }

    /// <summary>替换按字面量匹配，全部替换不重复处理新插入的结果，支持撤销。</summary>
    [StaFact]
    public void Replace_UsesOriginalMatchesAndOneUndo()
    {
        const string original = "# [a]\r\n[a] [a]";
        var control = Create(original);
        var editor = control.TextEditor;
        var bar = control.FindBar;
        Assert.True(bar.HandleKey(Key.H, ModifierKeys.Control));
        bar.Query.Text = "[a]";
        bar.Replacement.Text = "[a]x";
        int updates = 0;
        editor.Document.Changed += (_, _) => updates++;
        bar.Replace(true);
        Assert.Equal(1, updates);
        Assert.Equal("# [a]x\r\n[a]x [a]x", control.Text);
        Assert.Equal("已替换 3 处", bar.Counter.Text);
        editor.Undo();
        Assert.Equal(original, control.Text);
        bar.Replacement.Clear();
        editor.Select(0, 1);
        bar.Replace(false);
        Assert.Equal(original, control.Text);
        Assert.Equal("[a]", editor.SelectedText);
        bar.Replace(false);
        Assert.Equal("# \r\n[a] [a]", control.Text);
        Assert.Equal("[a]", editor.SelectedText);
    }

    /// <summary>只读笔记允许查找，切换笔记清理上次的搜索和替换词。</summary>
    [StaFact]
    public void Replace_ReadOnlyAndDocumentSwitchBlockWrites()
    {
        var control = Create("保留内容");
        control.TextEditor.IsReadOnly = true;
        var bar = control.FindBar;
        bar.Open(true);
        bar.Query.Text = "保留";
        bar.Replacement.Text = "替换";
        Assert.Equal("保留", control.TextEditor.SelectedText);
        Assert.Equal(Visibility.Collapsed, bar.ReplacementRow.Visibility);
        bar.Replace(true);
        Assert.Equal("保留内容", control.Text);
        control.Text = "新内容";
        Assert.Equal(Visibility.Collapsed, bar.Visibility);
        Assert.Empty(bar.Query.Text);
        Assert.Empty(bar.Replacement.Text);
    }

    /// <summary>跨过对齐分隔行和转义符，末格追加空行并把光标放在首格空白之间。</summary>
    [StaFact]
    public void Table_TabSkipsSeparatorAndEscapedPipeAndAppendsOneRow()
    {
        const string original = "| 名称 | 值 |\r\n| --- | ---: |\r\n| 左\\|右 | 2 |";
        var editor = new TextEditor { Text = original };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.CaretOffset = original.IndexOf('值');
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal(original.IndexOf('左'), editor.CaretOffset);
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.Shift));
        Assert.Equal(original.IndexOf('值'), editor.CaretOffset);
        editor.CaretOffset = original.IndexOf('左');
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal(original.IndexOf('2'), editor.CaretOffset);
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal(original + "\r\n|  |  |", editor.Text);
        Assert.Equal(original.Length + 4, editor.CaretOffset);
        Assert.True(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.Equal(original.Length + 7, editor.CaretOffset);
        editor.Undo();
        Assert.Equal(original, editor.Text);
    }

    /// <summary>从表头回车应在分隔行后插入，代码块内的管道表格不接管按键。</summary>
    [StaFact]
    public void Table_EnterPreservesHeaderAndExcludesFence()
    {
        const string source = "A | B\n--- | ---\n1 | 2";
        var editor = new TextEditor { Text = source };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.CaretOffset = source.IndexOf('\n');
        Assert.True(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        Assert.Equal("A | B\n--- | ---\n|  |  |\n1 | 2", editor.Text);
        editor.Text = "~~~\n" + source + "\n~~~";
        editor.CaretOffset = editor.Document.GetLineByNumber(4).EndOffset;
        Assert.False(input.TryHandleKey(Key.Tab, ModifierKeys.None));
        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
    }

    /// <summary>保留围栏缩进、长度与换行符，不重复补全已配对的围栏。</summary>
    [StaFact]
    public void Completion_FencesPreserveIndentAndSkipExistingCloser()
    {
        const string original = "正文\r\n  ~~~~cs";
        var editor = new TextEditor { Text = original };
        var input = new MarkdownEditorInput(editor, new MarkdownDocumentModel(editor.Document), () => false);
        editor.CaretOffset = original.Length;
        Assert.True(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        Assert.Equal(original + "\r\n  \r\n  ~~~~", editor.Text);
        Assert.Equal(original.Length + 4, editor.CaretOffset);
        editor.CaretOffset = original.Length;
        Assert.False(input.TryHandleKey(Key.Enter, ModifierKeys.None));
        editor.Undo();
        Assert.Equal(original, editor.Text);
    }

    /// <summary>只有真实的链接标签触发括号补全，正常输入地址后右括号跳过已补齐的字符。</summary>
    [StaFact]
    public void Completion_LinkSkipsClosingParenthesisAndLeavesCodeAlone()
    {
        var control = Create("[站点]");
        var editor = control.TextEditor;
        editor.CaretOffset = editor.Document.TextLength;
        editor.TextArea.PerformTextInput("(");
        Assert.Equal("[站点]()", editor.Text);
        editor.TextArea.PerformTextInput("https://example.org");
        editor.TextArea.PerformTextInput(")");
        Assert.Equal("[站点](https://example.org)", editor.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
        control.Text = "~~~\n[示例]\n~~~";
        editor.CaretOffset = editor.Document.GetLineByNumber(2).EndOffset;
        editor.TextArea.PerformTextInput("(");
        Assert.Equal("~~~\n[示例](\n~~~", editor.Text);
    }

    /// <summary>先闭合地址内部的括号，最后才越过链接的结束符。任务框、转义标签按原样输入。</summary>
    [StaFact]
    public void Completion_PreservesNestedUrlAndSkipsNonLinks()
    {
        var control = Create("[链接]");
        var editor = control.TextEditor;
        editor.CaretOffset = editor.Document.TextLength;
        foreach (string input in new[] { "(", "https://example.org/a(b", ")", "/c", ")" })
        {
            editor.TextArea.PerformTextInput(input);
        }

        Assert.Equal("[链接](https://example.org/a(b)/c)", editor.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
        foreach (string text in new[] { "- [ ]", "\\[转义]", "普通文字" })
        {
            control.Text = text;
            editor.CaretOffset = text.Length;
            editor.TextArea.PerformTextInput("(");
            Assert.Equal(text + "(", editor.Text);
        }
    }

    /// <summary>在 STA 测试线程完成控件的一次性初始化。</summary>
    private static MarkdownEditorControl Create(string text)
    {
        var control = new MarkdownEditorControl { Text = text };
        control.TextEditor.ApplyTemplate();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        return control;
    }

    private static FoldingManager GetManager(TextEditor editor)
        => Assert.IsAssignableFrom<FoldingManager>(editor.TextArea.TextView.Services.GetService(typeof(FoldingManager)));
}
