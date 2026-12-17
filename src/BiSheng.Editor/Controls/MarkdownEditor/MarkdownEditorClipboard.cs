using System.Windows;
using BiSheng.Editor.Clipboard;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;

namespace BiSheng.Editor.Controls.MarkdownEditor;

/// <summary>连接 AvalonEdit 和剪贴板，保留复制原文，并将粘贴图片转换为笔记引用。</summary>
internal sealed class MarkdownEditorClipboard(TextEditor editor)
{
    /// <summary>
    /// 粘贴图片：以 UUID 保存文件，按实际格式记录路径，正文只引用与扩展名无关的 URI。
    /// </summary>
    internal bool TryPasteImage(string imageSaveDirectory, Action<Guid, string>? onPasted)
    {
        if (!ClipboardHelper.HasImageInClipboard())
        {
            return false;
        }

        // 生成 UUID 作为文件名
        var imageId = Guid.NewGuid();
        string fileName = $"{imageId}.png";

        var imagePath = ClipboardHelper.GetImageFromClipboard(imageSaveDirectory, fileName);
        if (imagePath == null)
        {
            return false;
        }

        // 插入 bisheng:// 自定义 URI
        string insertText = $"![image](bisheng://img/{imageId})";
        int offset = editor.CaretOffset;
        editor.Document.Insert(offset, insertText);
        editor.CaretOffset = offset + insertText.Length;

        // 通知宿主应用记录图片元数据
        onPasted?.Invoke(imageId, imagePath);
        return true;
    }

    /// <summary>仅替换选区的 HTML 格式，保留原文及整行复制标志，由 AvalonEdit 统一写入剪贴板。</summary>
    internal void OnCopying(object sender, DataObjectCopyingEventArgs e)
    {
        if (e.IsDragDrop || editor.SelectionLength == 0 || e.DataObject is not DataObject data
            || !data.GetDataPresent(DataFormats.Html))
        {
            return;
        }

        var html = ClipboardHelper.MarkdownToSimpleHtml(editor.SelectedText.ReplaceLineEndings("\n"));
        HtmlClipboard.SetHtml(data, html);
    }
}
