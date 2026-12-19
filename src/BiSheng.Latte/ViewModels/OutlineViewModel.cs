using System.Collections.ObjectModel;
using BiSheng.Latte.Models;
using BiSheng.Editor.Model;
using BiSheng.Editor.Parsing;
using ICSharpCode.AvalonEdit.Document;

namespace BiSheng.Latte.ViewModels;

/// <summary>根据编辑器标题索引和文档锚点增量更新当前笔记的大纲。</summary>
public class OutlineViewModel
{
    private TextDocument? _document;
    private Dictionary<OutlineItem, OutlineItem?> _parents = new();
    private readonly List<OutlineItem> _ordered = new();

    /// <summary>大纲树根节点</summary>
    public ObservableCollection<OutlineItem> Items { get; } = new();

    /// <summary>切换或关闭笔记时丢弃旧节点及锚点，同一个编辑器文档可能被下篇笔记复用。</summary>
    public void Reset()
    {
        _document = null;
        _parents.Clear();
        _ordered.Clear();
        if (Items.Count > 0)
        {
            Items.Clear();
        }
    }

    /// <summary>在 UI 线程将当前文档的标题快照同步到大纲，复用锚点仍在对应标题行的节点。</summary>
    internal void ApplyHeadings(TextDocument document, IEnumerable<MarkdownHeading> flatItems)
    {
        if (!ReferenceEquals(_document, document))
        {
            Reset();
            _document = document;
        }

        // 编辑器提供可索引的有序标题。其他枚举来源仍走单次遍历，避免重复消费。
        if (flatItems is IList<MarkdownHeading> headings && TryUpdateTitles(headings))
        {
            return;
        }

        var existing = GetItemsByLine(document);
        _ordered.Clear();
        var roots = new List<OutlineItem>();
        var parents = new Dictionary<OutlineItem, OutlineItem?>();
        var children = new Dictionary<OutlineItem, List<OutlineItem>>();
        var stack = new Stack<OutlineItem>();
        foreach (var heading in flatItems)
        {
            if (!existing.TryGetValue(heading.LineNumber, out var item))
            {
                var line = document.GetLineByNumber(heading.LineNumber);
                // 锚点放在首个 # 之后，保证整行删除时它随原位置消失。
                item = new OutlineItem(document.CreateAnchor(line.Offset + heading.Indent + 1), heading);
            }
            else
            {
                item.Title = heading.Title;
                item.Level = heading.Level;
            }

            while (stack.TryPeek(out var previous) && previous.Level >= item.Level)
            {
                stack.Pop();
            }

            if (stack.TryPeek(out var parent))
            {
                if (!children.TryGetValue(parent, out var siblings))
                {
                    siblings = new List<OutlineItem>();
                    children.Add(parent, siblings);
                }

                siblings.Add(item);
            }
            else
            {
                roots.Add(item);
            }

            parents.Add(item, parent);
            _ordered.Add(item);
            stack.Push(item);
        }

        ApplyTree(roots, parents, children);
    }

    /// <summary>标题改名或正文增删行时，先核对全部锚点和层级，再原位更新文字，避免重建父子映射。</summary>
    private bool TryUpdateTitles(IList<MarkdownHeading> headings)
    {
        if (_ordered.Count != headings.Count)
        {
            return false;
        }

        for (int i = 0; i < _ordered.Count; i++)
        {
            var item = _ordered[i];
            var heading = headings[i];
            // 数量相同也可能是删掉一个标题并在别处新增，不能把旧选中状态交给新节点。
            if (item.Level != heading.Level || item.Anchor.IsDeleted || item.Anchor.Line != heading.LineNumber)
            {
                return false;
            }
        }

        for (int i = 0; i < _ordered.Count; i++)
        {
            _ordered[i].Title = headings[i].Title;
        }

        return true;
    }

    /// <summary>根据实时锚点定位标题，等待大纲刷新期间也能跳到文档中的正确位置。</summary>
    internal DocumentLine? FindHeadingLine(TextDocument document, OutlineItem item)
    {
        if (!ReferenceEquals(document, _document) || !_parents.ContainsKey(item) || item.Anchor.IsDeleted)
        {
            return null;
        }

        var line = document.GetLineByOffset(item.Anchor.Offset);
        return GetHeadingTitle(document.GetText(line.Offset, line.Length), out _).IsEmpty ? null : line;
    }

    /// <summary>建立实时行号到旧节点的映射。合并两行时，保留锚点最靠近行首的旧节点。</summary>
    private Dictionary<int, OutlineItem> GetItemsByLine(TextDocument document)
    {
        var existing = new Dictionary<int, OutlineItem>(_parents.Count);
        foreach (var item in _parents.Keys)
        {
            if (item.Anchor.IsDeleted)
            {
                continue;
            }

            int offset = item.Anchor.Offset;
            int line = document.GetLineByOffset(offset).LineNumber;
            if (!existing.TryGetValue(line, out var earlier) || offset < earlier.Anchor.Offset)
            {
                existing[line] = item;
            }
        }

        return existing;
    }

    /// <summary>只变更增删或换父级的节点，避免正文编辑导致 TreeView 重建容器。</summary>
    private void ApplyTree(
        List<OutlineItem> roots,
        Dictionary<OutlineItem, OutlineItem?> parents,
        Dictionary<OutlineItem, List<OutlineItem>> children)
    {
        var selected = _parents.Keys.FirstOrDefault(item => item.IsSelected);
        foreach (var (item, oldParent) in _parents)
        {
            if (!parents.TryGetValue(item, out var newParent) || !ReferenceEquals(oldParent, newParent))
            {
                (oldParent?.Children ?? Items).Remove(item);
            }
        }

        ApplyOrder(Items, roots);
        foreach (var (parent, siblings) in children)
        {
            ApplyOrder(parent.Children, siblings);
        }

        // WPF 移除选中容器时可能自动选中父级或首项，恢复用户原先选的节点。
        foreach (var item in parents.Keys)
        {
            if (!ReferenceEquals(item, selected) && item.IsSelected)
            {
                item.IsSelected = false;
            }
        }

        if (selected != null)
        {
            if (parents.ContainsKey(selected))
            {
                RevealMovedSelection(selected, parents);
                selected.IsSelected = true;
            }
            else
            {
                selected.IsSelected = false;
            }
        }

        _parents = parents;
    }

    /// <summary>选中节点或其祖先换了父级时，展开它的新路径以保持选中项可见。</summary>
    private void RevealMovedSelection(OutlineItem selected, Dictionary<OutlineItem, OutlineItem?> parents)
    {
        for (OutlineItem? item = selected; item != null; item = parents[item])
        {
            if (!_parents.TryGetValue(item, out var oldParent) || !ReferenceEquals(oldParent, parents[item]))
            {
                for (var parent = parents[selected]; parent != null; parent = parents[parent])
                {
                    parent.IsExpanded = true;
                }

                return;
            }
        }
    }

    /// <summary>在原集合中插入或移动节点，已经在正确位置的节点不触发集合变更。</summary>
    private static void ApplyOrder(ObservableCollection<OutlineItem> current, List<OutlineItem> desired)
    {
        for (int index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            if (index == current.Count)
            {
                current.Add(item);
            }
            else if (!ReferenceEquals(current[index], item))
            {
                int previousIndex = current.IndexOf(item);
                if (previousIndex >= 0)
                {
                    current.Move(previousIndex, index);
                }
                else
                {
                    current.Insert(index, item);
                }
            }
        }
    }

    /// <summary>返回标题正文，同时识别级别；导航和后台解析使用同一规则。</summary>
    private static ReadOnlySpan<char> GetHeadingTitle(ReadOnlySpan<char> line, out int level)
    {
        level = LineMarkdownAnalyzer.GetHeadingLevel(line, out int prefix);
        return level > 0 ? line[prefix..].TrimEnd() : default;
    }
}
