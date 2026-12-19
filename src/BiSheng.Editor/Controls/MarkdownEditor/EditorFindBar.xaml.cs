using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>在当前笔记的 Markdown 原文中按字面量查找和替换，匹配位置始终对应文档偏移。</summary>
internal partial class EditorFindBar : UserControl
{
    private readonly List<int> _matches = new();
    private TextEditor _editor = null!;
    private MarkdownFolding _folding = null!;

    public EditorFindBar()
    {
        InitializeComponent();
    }

    /// <summary>仅在编辑器首次加载时连接事件，避免随模板重载重复注册。</summary>
    internal void Attach(TextEditor editor, MarkdownFolding folding)
    {
        _editor = editor;
        _folding = folding;
        Query.TextChanged += (_, _) => Refresh(select: true);
        CaseSensitive.Checked += (_, _) => Refresh(select: true);
        CaseSensitive.Unchecked += (_, _) => Refresh(select: true);
        editor.Document.UpdateFinished += (_, _) => Refresh(select: false);
    }

    /// <summary>保留 Ctrl+Shift+F 给宿主的跨笔记搜索，查找栏打开时才处理导航键。</summary>
    internal bool HandleKey(Key key, ModifierKeys modifiers)
    {
        if (modifiers == ModifierKeys.Control && key is Key.F or Key.H)
        {
            Open(key == Key.H);
            return true;
        }

        if (Visibility != Visibility.Visible)
        {
            return false;
        }

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            Close();
            return true;
        }

        if (modifiers is ModifierKeys.None or ModifierKeys.Shift
            && (key == Key.F3 || key == Key.Enter && (Query.IsKeyboardFocused || Replacement.IsKeyboardFocused)))
        {
            if (key == Key.Enter && Replacement.IsKeyboardFocused && modifiers == ModifierKeys.None)
            {
                Replace(all: false);
            }
            else
            {
                Move(modifiers == ModifierKeys.Shift);
            }

            return true;
        }

        return false;
    }

    /// <summary>优先用单行选区初始化查找词。只读笔记可以查找，但不提供写操作。</summary>
    internal void Open(bool replace)
    {
        if (!IsKeyboardFocusWithin && _editor.SelectionLength > 0 && !_editor.TextArea.Selection.IsMultiline)
        {
            Query.Text = _editor.SelectedText;
        }

        Toggle.Visibility = _editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        ReplacementRow.Visibility = replace && !_editor.IsReadOnly ? Visibility.Visible : Visibility.Collapsed;
        Visibility = Visibility.Visible;
        Refresh(select: true);
        Query.Focus();
        Query.SelectAll();
    }

    /// <summary>切换笔记时丢弃上一个文档的匹配偏移和待替换内容。</summary>
    internal void Reset()
    {
        Visibility = Visibility.Collapsed;
        _matches.Clear();
        Query.Clear();
        Replacement.Clear();
    }

    private void Close()
    {
        _editor.Focus();
        Visibility = Visibility.Collapsed;
        _matches.Clear();
    }

    /// <summary>只在查找条件或文档内容变化时重建非重叠匹配，导航不再扫描全文。</summary>
    private void Refresh(bool select)
    {
        if (Visibility != Visibility.Visible)
        {
            return;
        }

        _matches.Clear();
        string query = Query.Text;
        if (query.Length != 0)
        {
            string text = _editor.Document.Text;
            var comparison = CaseSensitive.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int offset = 0;
            while ((offset = text.IndexOf(query, offset, comparison)) >= 0)
            {
                _matches.Add(offset);
                offset += query.Length;
            }
        }

        if (select && _matches.Count > 0)
        {
            SelectAtOrAfter(_editor.SelectionStart);
        }
        else
        {
            Counter.Text = query.Length == 0 ? "" : $"{_matches.Count} 处";
        }
    }

    /// <summary>从选区的实际位置开始循环查找，允许用户将光标移到另一段后继续。</summary>
    internal void Move(bool previous)
    {
        if (_matches.Count == 0)
        {
            return;
        }

        int index = _matches.BinarySearch(_editor.SelectionStart);
        if (index < 0)
        {
            index = ~index;
        }
        else if (!previous && _editor.SelectionLength == Query.Text.Length)
        {
            index++;
        }

        SelectMatch(previous ? index - 1 : index);
    }

    private void SelectAtOrAfter(int offset)
    {
        int index = _matches.BinarySearch(offset);
        SelectMatch(index < 0 ? ~index : index);
    }

    /// <summary>展开所有遮住匹配文字的标题，再滚动到结果，保持输入焦点在查找栏。</summary>
    private void SelectMatch(int index)
    {
        index = (index + _matches.Count) % _matches.Count;
        int offset = _matches[index];
        _folding.Reveal(offset);
        _editor.Select(offset, Query.Text.Length);
        _editor.TextArea.Caret.BringCaretToView();
        Counter.Text = $"{index + 1} / {_matches.Count}";
    }

    /// <summary>单次替换必须命中当前选区。批量替换基于原始匹配构造结果，只提交一次文档变更。</summary>
    internal void Replace(bool all)
    {
        if (_editor.IsReadOnly || _matches.Count == 0)
        {
            return;
        }

        int offset = _editor.SelectionStart;
        string replacement = Replacement.Text;
        int length = Query.Text.Length;
        if (!all && (_editor.SelectionLength != length || _matches.BinarySearch(offset) < 0))
        {
            SelectAtOrAfter(offset);
            return;
        }

        var document = _editor.Document;
        int start = all ? _matches[0] : offset;
        int end = (all ? _matches[^1] : offset) + length;
        var range = new TextSegment { StartOffset = start, EndOffset = end };
        var writable = _editor.TextArea.ReadOnlySectionProvider.GetDeletableSegments(range);
        if (!writable.Any(segment => segment.Offset == start && segment.EndOffset == end))
        {
            Counter.Text = "含只读区域";
            return;
        }

        if (all)
        {
            int count = _matches.Count;
            // 避免同一长行上的大量命中触发逐次正则解析和大纲重建。
            string source = document.Text;
            int cursor = start;
            var output = new StringBuilder(end - start);
            foreach (int match in _matches)
            {
                output.Append(source, cursor, match - cursor);
                output.Append(replacement);
                cursor = match + length;
            }

            document.Replace(start, end - start, output.ToString());
            _editor.Select(start, 0);
            Counter.Text = $"已替换 {count} 处";
            return;
        }

        document.Replace(offset, length, replacement);
        if (_matches.Count > 0)
        {
            SelectAtOrAfter(offset + replacement.Length);
        }
    }

    private void ToggleClick(object sender, RoutedEventArgs e) => Open(ReplacementRow.Visibility != Visibility.Visible);
    private void PreviousClick(object sender, RoutedEventArgs e) => Move(true);
    private void NextClick(object sender, RoutedEventArgs e) => Move(false);
    private void ReplaceClick(object sender, RoutedEventArgs e) => Replace(false);
    private void ReplaceAllClick(object sender, RoutedEventArgs e) => Replace(true);
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
