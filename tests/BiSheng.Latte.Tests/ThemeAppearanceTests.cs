using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;
using BiSheng.Latte.Models;

namespace BiSheng.Latte.Tests;

/// <summary>检查内置配色、编辑器映射和 WPF 实际绘制使用的资源。</summary>
[Collection("WpfSta")]
public class ThemeAppearanceTests
{
    /// <summary>固定样稿的关键色，并覆盖暗色按钮和深浅不同的工具栏。</summary>
    [StaFact]
    public void Presets_KeepDistinctPalettesAndReadableText()
    {
        var expected = new Dictionary<string, string>
        {
            ["Latte"] = "#FFFCF8 #F5EFE6 #332923 #42362B #756452 #85562F #EAD9C4 #EEE3D5",
            ["Light"] = "#FFFFFF #F2F5F9 #F5F7FB #27374B #53667D #225FAA #DCEAFC #E7EFF9",
            ["Dark"] = "#212327 #191B1E #141518 #DBDDE1 #ACB2BD #E3B880 #42372C #30343B",
            ["翰墨书香"] = "#FFFDF6 #F3EEE1 #F0E9DC #342B22 #706454 #A5332B #F3DDD4 #F3E9DE",
        };

        var resources = new ResourceDictionary();
        foreach (var theme in ThemeManager.GetBuiltInThemes())
        {
            theme.ApplyToResources(resources);
            Assert.Equal(expected[theme.Name], string.Join(" ", theme.NoteBackground, theme.Surface,
                theme.ToolbarBg, theme.NoteText, theme.TextSecondary, theme.Accent, theme.Selected, theme.Hover));
            expected.Remove(theme.Name);

            CheckContrast(theme.NoteText, theme.NoteBackground);
            CheckContrast(theme.NoteLink, theme.NoteBackground);
            CheckContrast(theme.InlineCodeFg, theme.InlineCodeBg);
            CheckContrast(theme.QuoteText, theme.QuoteBg);
            CheckContrast(theme.TextSecondary, theme.Surface);
            CheckContrast(theme.TextMuted, theme.SurfaceAlt);
            CheckContrast(theme.Text, theme.Selected);
            CheckContrast(theme.Text, theme.Hover);
            foreach (string key in new[] { "Accent", "AccentHover", "Danger", "Success", "TextSecondary" })
            {
                CheckContrast(resources["Brush.On" + key].ToString()!, resources["Brush." + key].ToString()!);
            }

            foreach (string key in new[] { ThemeBrushKeys.ToolbarIcon, ThemeBrushKeys.ToolbarText,
                ThemeBrushKeys.ToolbarSuccess, ThemeBrushKeys.ToolbarDanger, ThemeBrushKeys.ToolbarAccent })
            {
                CheckContrast(resources[key].ToString()!, theme.ToolbarBg);
                CheckContrast(resources[key].ToString()!, theme.ToolbarHover);
            }
        }

        Assert.Empty(expected);
    }

    /// <summary>编辑器独立使用时，应与客户端同名预设的每种画刷保持一致。</summary>
    [StaFact]
    public void StandaloneEditor_MatchesAppBrushes()
    {
        var cases = new[]
        {
            (ThemeDefinition.LightPreset(), MarkdownTheme.Light),
            (ThemeDefinition.DarkPreset(), MarkdownTheme.Dark),
            (ThemeDefinition.LattePreset(), MarkdownTheme.Latte),
        };

        foreach (var (theme, standalone) in cases)
        {
            var mapped = theme.ToMarkdownTheme();
            foreach (var property in typeof(MarkdownTheme).GetProperties().Where(p => p.PropertyType == typeof(Brush)))
            {
                Assert.Equal(property.GetValue(mapped)?.ToString(), property.GetValue(standalone)?.ToString());
            }
        }
    }

    /// <summary>应用和再次保存旧主题时，保留用户选择的图标色及旧版选中边框字段。</summary>
    [StaFact]
    public void CustomTheme_RoundTripsEditableColors()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(directory.FullName, "旧主题.json");
            File.WriteAllText(file, """
                {"Name":"旧主题","ToolbarIcon":"#88BBCC","Accent":"#FFD796","Surface":"#EDE6DC","SelectedBorder":"#1088B2"}
                """);
            var theme = Assert.IsType<ThemeDefinition>(ThemeDefinition.LoadFromFile(file));
            var resources = new ResourceDictionary();
            theme.ApplyToResources(resources);
            Assert.Equal("#FF88BBCC", resources[ThemeBrushKeys.ToolbarIcon].ToString());
            Assert.Equal("#FFEDE6DC", resources[ThemeBrushKeys.OutlineBg].ToString());
            CheckContrast(resources[ThemeBrushKeys.OnAccent].ToString()!, theme.Accent);

            theme.SaveToFile(directory.FullName);
            var saved = Assert.IsType<ThemeDefinition>(ThemeDefinition.LoadFromFile(file));
            Assert.Equal("#88BBCC", saved.ToolbarIcon);
            Assert.Equal("#FFD796", saved.Accent);
            Assert.Equal("#1088B2", saved.SelectedBorder);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>全局正文样式不可覆盖弹窗按钮中自动生成的文字，切换主题后也要同步更新。</summary>
    [StaFact]
    public void DialogText_InheritsButtonForegroundAfterThemeChange()
    {
        var host = new Grid();
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.Magenta));
        host.Resources[typeof(TextBlock)] = textStyle;
        var styles = new ResourceDictionary
        {
            Source = new Uri("/BiSheng.Latte;component/Resources/DialogStyles.xaml", UriKind.Relative),
        };
        styles["UIFont"] = SystemFonts.MessageFontFamily;
        host.Resources.MergedDictionaries.Add(styles);
        var button = new Button { Content = "确定", Style = (Style)styles["DialogButtonPrimary"] };
        host.Children.Add(button);

        foreach (var theme in ThemeManager.GetBuiltInThemes())
        {
            theme.ApplyToResources(host.Resources);
            host.Measure(new Size(120, 48));
            host.Arrange(new Rect(0, 0, 120, 48));
            host.UpdateLayout();
            var border = Assert.IsType<Border>(button.Template.FindName("Bd", button));
            var label = Assert.IsType<TextBlock>(VisualTreeHelper.GetChild(border.Child, 0));
            Assert.Equal(button.Foreground, label.Foreground);
            CheckContrast(label.Foreground.ToString(), border.Background.ToString());
        }
    }

    /// <summary>从编译后的资源包解析所有图标，防止未嵌入字体或码位错误导致方框占位。</summary>
    [StaFact]
    public void Icons_RenderAndFollowDynamicResources()
    {
        var icons = new ResourceDictionary
        {
            Source = new Uri("/BiSheng.Latte;component/Resources/Fonts/IconResources.xaml", UriKind.Relative),
        };
        var family = Assert.IsType<FontFamily>(icons["IconFont"]);
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Assert.True(typeface.TryGetGlyphTypeface(out var font));
        Assert.Contains("font_family", font.FamilyNames.Values);

        var keys = icons.Keys.OfType<string>().Where(key => key.StartsWith("Icon.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(51, keys.Length);
        foreach (var state in Enum.GetValues<ConnectionDisplayState>())
        {
            Assert.Contains($"Icon.{state}", keys);
        }

        var seen = new HashSet<char>();
        var label = new TextBlock();
        label.Resources.MergedDictionaries.Add(icons);
        var themes = ThemeManager.GetBuiltInThemes();
        foreach (string key in keys)
        {
            label.Text = Assert.IsType<string>(icons[key]);
            char code = Assert.Single(label.Text);
            Assert.True(seen.Add(code), $"重复码位 {key}");
            Assert.True(font.CharacterToGlyphMap.TryGetValue(code, out ushort index) && index != 0, key);
            Assert.False(font.GetGlyphOutline(index, 24, 24).Bounds.IsEmpty, key);
            string style = key switch
            {
                "Icon.Pin" or "Icon.Favorite" => "NavMarkerIcon",
                "Icon.ChevronRight" or "Icon.ChevronDown" => "ChevronIcon",
                _ => "LineIcon",
            };
            label.Style = (Style)icons[style];
            Assert.Equal(family, label.FontFamily);
            foreach (var theme in themes)
            {
                theme.ApplyToResources(label.Resources);
                string expected = style == "NavMarkerIcon" ? theme.Accent : theme.TextSecondary;
                Assert.Equal(ColorConverter.ConvertFromString(expected), ((SolidColorBrush)label.Foreground).Color);
                label.Measure(new Size(24, 24));
                label.Arrange(new Rect(0, 0, 24, 24));
                var bitmap = new RenderTargetBitmap(24, 24, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(label);
                var pixels = new int[24 * 24];
                bitmap.CopyPixels(pixels, 24 * sizeof(int), 0);
                Assert.Contains(pixels, pixel => pixel != 0);
            }
        }
    }

    /// <summary>折叠边栏复用冻结轮廓，任务复选框的勾选操作只切换字形和颜色。</summary>
    [StaFact]
    public void EditorIcons_UseSharedOutlinesAndTaskGlyphs()
    {
        var icons = new ResourceDictionary
        {
            Source = new Uri("/BiSheng.Latte;component/Resources/Fonts/IconResources.xaml", UriKind.Relative),
        };
        foreach (string key in new[] { "FoldingMargin.ExpandedIcon", "FoldingMargin.CollapsedIcon" })
        {
            var outline = Assert.IsAssignableFrom<Geometry>(icons[key]);
            Assert.False(outline.Bounds.IsEmpty);
            Assert.True(outline.IsFrozen);
            Assert.Same(outline, icons[key]);
        }

        var box = new CheckBox
        {
            Template = (ControlTemplate)icons["Editor.TaskCheckBoxTemplate"],
            BorderBrush = Brushes.Gray,
            Foreground = Brushes.Blue,
        };
        box.ApplyTemplate();
        var label = Assert.IsType<TextBlock>(box.Template.FindName("Box", box));
        Assert.Equal(icons["Icon.TaskUnchecked"], label.Text);
        Assert.Equal(box.BorderBrush, label.Foreground);
        box.IsChecked = true;
        Assert.Equal(icons["Icon.TaskChecked"], label.Text);
        Assert.Equal(box.Foreground, label.Foreground);
    }

    /// <summary>用 sRGB 线性化公式独立校验普通字号文字的最低对比度。</summary>
    private static void CheckContrast(string foreground, string background)
    {
        static double Linear(double value)
        {
            value /= 255;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        static double Luminance(string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        double a = Luminance(foreground);
        double b = Luminance(background);
        double ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        Assert.True(ratio >= 4.5, $"{foreground} / {background} 对比度为 {ratio:F2}");
    }
}
