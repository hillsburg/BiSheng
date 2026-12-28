using System.Windows.Controls;
using System.Windows.Data;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Editor.Model;
using ICSharpCode.AvalonEdit.Rendering;

namespace BiSheng.Editor.Rendering;

/// <summary>起始围栏的预览顶栏，使用当前编辑器的视口宽度、字号和主题颜色。</summary>
internal partial class CodeBlockHeader : Grid
{
    internal CodeBlockHeader(TextView view, LineState opening, MarkdownTheme theme)
    {
        InitializeComponent();
        SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = view });
        double size = Math.Max(11, TextBlock.GetFontSize(view) * 0.82);
        LanguageLabel.FontSize = size;
        LanguageLabel.Foreground = theme.TextColor;
        LanguageLabel.Text = GetLanguageLabel(opening);
        CopyButton.FontSize = size;
        CopyButton.Foreground = theme.TextColor;
        CopyButton.BorderBrush = theme.CodeBlockBorder;
        Separator.Background = theme.CodeBlockBorder;
    }

    /// <summary>只展示围栏首词，避免文件名等附加信息挤占窄窗口的操作区。</summary>
    private static string GetLanguageLabel(LineState opening)
    {
        string? language = opening.Fence.GetLanguage(opening.RawText);
        return language switch
        {
            null or "txt" or "text" => "纯文本",
            "ts" or "typescript" => "TypeScript",
            "json" or "sql" or "c" => language.ToUpperInvariant(),
            _ => FencedCodeHighlighter.ResolveLanguage(language)?.Name ?? language
        };
    }
}
