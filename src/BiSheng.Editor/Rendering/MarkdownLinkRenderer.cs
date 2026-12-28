using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering;

/// <summary>让链接文字和地址共用 AvalonEdit 的 Ctrl+单击导航，普通单击仍然定位到源码。</summary>
internal sealed class MarkdownLinkRenderer(MarkdownDocumentModel model) : VisualLineElementGenerator
{
    /// <summary>模型按语法类别保存标记，取当前位置之后最早的链接或代码片段。</summary>
    public override int GetFirstInterestedOffset(int startOffset)
    {
        var line = CurrentContext.Document.GetLineByOffset(startOffset);
        var state = model.GetLineState(line.LineNumber - 1);
        // 代码示例中的裸地址也不能被后续的自动链接识别器接管。
        if (state.Type == LineType.CodeBlockContent && line.Length > 0 && startOffset == line.Offset)
        {
            return startOffset;
        }

        int first = -1;
        foreach (var marker in state.InlineMarkers)
        {
            int offset = line.Offset + marker.SyntaxStartIndex;
            if (marker.Style is InlineStyle.Link or InlineStyle.InlineCode
                && offset >= startOffset && (first < 0 || offset < first))
            {
                first = offset;
            }
        }

        return first;
    }

    /// <summary>将整段链接语法映射到同一目标，代码和无效地址仅显示文字。</summary>
    public override VisualLineElement? ConstructElement(int offset)
    {
        var line = CurrentContext.Document.GetLineByOffset(offset);
        var state = model.GetLineState(line.LineNumber - 1);
        if (state.Type == LineType.CodeBlockContent)
        {
            return new VisualLineText(CurrentContext.VisualLine, line.Length);
        }

        var marker = state.InlineMarkers.Find(item =>
            item.Style is InlineStyle.Link or InlineStyle.InlineCode && line.Offset + item.SyntaxStartIndex == offset);
        if (marker == null)
        {
            return null;
        }

        int length = marker.SyntaxEndIndex - marker.SyntaxStartIndex + 1;
        if (marker.Style == InlineStyle.InlineCode)
        {
            return new VisualLineText(CurrentContext.VisualLine, length);
        }

        string url = state.RawText[(marker.EndIndex + 3)..marker.SyntaxEndIndex].Trim();
        // 连同无效地址一起消费，防止内置识别器重新解释其中的片段。
        if (GetWebUri(url) is not { } uri)
        {
            return new VisualLineText(CurrentContext.VisualLine, length);
        }

        return new VisualLineLinkText(CurrentContext.VisualLine, length)
        {
            NavigateUri = uri,
            RequireControlModifierForClick = true
        };
    }

    /// <summary>正文与表格共享同一导航边界，仅允许没有用户信息的绝对网页地址。</summary>
    internal static Uri? GetWebUri(string? url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && uri.Host.Length > 0
            && uri.UserInfo.Length == 0 && uri.IsWellFormedOriginalString())
        {
            return uri;
        }

        return null;
    }
}
