using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using BiSheng.Editor.Controls.MarkdownEditor.Themes;

namespace BiSheng.Latte.Models;

/// <summary>
/// 统一主题定义：合并全局 UI 颜色 + 编辑器/笔记颜色
/// 内置预设（Light / Dark / Latte / 翰墨书香）为只读，用户主题可自由编辑
/// 持久化为 JSON 文件（hex 字符串格式，如 "#F8F4EF"）
/// </summary>
public class ThemeDefinition
{
    // ===== 元数据 =====

    /// <summary>主题名称（唯一标识，同时用作文件名）</summary>
    public string Name { get; set; } = "未命名";

    /// <summary>主题描述</summary>
    public string Description { get; set; } = "";

    /// <summary>是否为内置预设（内置预设不可编辑）</summary>
    public bool IsBuiltIn { get; set; }

    // ===== 全局 UI 颜色（对应 App.xaml 的 Brush.*）=====

    /// <summary>画布背景</summary>
    public string BgCanvas { get; set; } = "#FFFCF8";

    /// <summary>表面色</summary>
    public string Surface { get; set; } = "#F5EFE6";

    /// <summary>表面辅助色</summary>
    public string SurfaceAlt { get; set; } = "#FBF7F0";

    /// <summary>主文本</summary>
    public string Text { get; set; } = "#42362B";

    /// <summary>次要文本</summary>
    public string TextSecondary { get; set; } = "#756452";

    /// <summary>弱化文本</summary>
    public string TextMuted { get; set; } = "#796958";

    /// <summary>边框</summary>
    public string Border { get; set; } = "#E1D5C5";

    /// <summary>浅边框</summary>
    public string BorderLight { get; set; } = "#E8DED1";

    /// <summary>强调色</summary>
    public string Accent { get; set; } = "#85562F";

    /// <summary>强调色悬停</summary>
    public string AccentHover { get; set; } = "#714927";

    /// <summary>悬停背景</summary>
    public string Hover { get; set; } = "#EEE3D5";

    /// <summary>选中背景</summary>
    public string Selected { get; set; } = "#EAD9C4";

    /// <summary>兼容旧版主题 JSON 的选中边框，读写时保留原值。</summary>
    public string SelectedBorder { get; set; } = "#A88363";

    /// <summary>工具栏背景</summary>
    public string ToolbarBg { get; set; } = "#332923";

    /// <summary>工具栏文字</summary>
    public string ToolbarText { get; set; } = "#F4E6D5";

    /// <summary>工具栏图标</summary>
    public string ToolbarIcon { get; set; } = "#F4E6D5";

    /// <summary>工具栏悬停</summary>
    public string ToolbarHover { get; set; } = "#4A3F38";

    /// <summary>危险色</summary>
    public string Danger { get; set; } = "#B4332A";

    /// <summary>成功色</summary>
    public string Success { get; set; } = "#4D7455";

    /// <summary>下拉框背景（闭合态与下拉面板）</summary>
    public string ComboBoxBg { get; set; } = "#FFFCF8";

    /// <summary>Tab 标签未选中背景</summary>
    public string TabBg { get; set; } = "#F5EFE6";

    /// <summary>Tab 标签选中背景</summary>
    public string TabSelectedBg { get; set; } = "#FFFCF8";

    /// <summary>Tooltip 背景</summary>
    public string TooltipBg { get; set; } = "#30241A";

    /// <summary>Tooltip 文字</summary>
    public string TooltipText { get; set; } = "#FFFCF8";

    // ===== 编辑器/笔记颜色（对应 MarkdownTheme）=====

    /// <summary>笔记正文颜色</summary>
    public string NoteText { get; set; } = "#42362B";

    /// <summary>笔记背景色</summary>
    public string NoteBackground { get; set; } = "#FFFCF8";

    /// <summary>标题颜色</summary>
    public string NoteHeading { get; set; } = "#30241A";

    /// <summary>行内代码背景</summary>
    public string InlineCodeBg { get; set; } = "#F4EBDF";

    /// <summary>行内代码前景</summary>
    public string InlineCodeFg { get; set; } = "#85562F";

    /// <summary>代码块背景</summary>
    public string CodeBlockBg { get; set; } = "#FBF7F0";

    /// <summary>代码块边框</summary>
    public string CodeBlockBorder { get; set; } = "#E1D5C5";

    /// <summary>引用块边框</summary>
    public string QuoteBorder { get; set; } = "#85562F";

    /// <summary>引用块文字</summary>
    public string QuoteText { get; set; } = "#69472C";

    /// <summary>引用块背景</summary>
    public string QuoteBg { get; set; } = "#F6EEE3";

    /// <summary>链接颜色</summary>
    public string NoteLink { get; set; } = "#85562F";

    /// <summary>分割线颜色</summary>
    public string NoteHR { get; set; } = "#E1D5C5";

    /// <summary>列表符号颜色</summary>
    public string NoteBullet { get; set; } = "#85562F";

    /// <summary>光标颜色</summary>
    public string CaretColor { get; set; } = "#42362B";

    // ===== 内容字体 =====

    /// <summary>
    /// 编辑器正文字体回退栈（逗号分隔，须为系统已安装字体）。
    /// 解析时由 FontCatalog 自动追加最终保底。
    /// </summary>
    public string ContentFontFamily { get; set; } = FontCatalog.DefaultStack;

    // ===== 内置预设工厂方法 =====

    /// <summary>浅色预设</summary>
    public static ThemeDefinition LightPreset() => new()
    {
        Name = "Light",
        Description = "清新白底，标准配色",
        IsBuiltIn = true,
        BgCanvas = "#FFFFFF",
        Surface = "#F2F5F9",
        SurfaceAlt = "#F9FAFC",
        Text = "#27374B",
        TextSecondary = "#53667D",
        TextMuted = "#596C82",
        Border = "#D9E2EE",
        BorderLight = "#E2E9F2",
        Accent = "#225FAA",
        AccentHover = "#1C5090",
        Hover = "#E7EFF9",
        Selected = "#DCEAFC",
        ToolbarBg = "#F5F7FB",
        ToolbarText = "#35455B",
        ToolbarIcon = "#35455B",
        ToolbarHover = "#E3E6EC",
        Danger = "#B82D3D",
        Success = "#2A7563",
        ComboBoxBg = "#FFFFFF",
        TabBg = "#F2F5F9",
        TabSelectedBg = "#FFFFFF",
        TooltipBg = "#18283E",
        TooltipText = "#FFFFFF",
        // 编辑器
        NoteText = "#27374B",
        NoteBackground = "#FFFFFF",
        NoteHeading = "#18283E",
        InlineCodeBg = "#F3F6FA",
        InlineCodeFg = "#225FAA",
        CodeBlockBg = "#F9FAFC",
        CodeBlockBorder = "#D9E2EE",
        QuoteBorder = "#225FAA",
        QuoteText = "#2B5183",
        QuoteBg = "#EFF5FD",
        NoteLink = "#225FAA",
        NoteHR = "#D9E2EE",
        NoteBullet = "#225FAA",
        CaretColor = "#27374B",
        ContentFontFamily = FontCatalog.DefaultStack,
    };

    /// <summary>深色预设</summary>
    public static ThemeDefinition DarkPreset() => new()
    {
        Name = "Dark",
        Description = "护眼暗色，减少眩光",
        IsBuiltIn = true,
        BgCanvas = "#212327",
        Surface = "#191B1E",
        SurfaceAlt = "#1E2024",
        Text = "#DBDDE1",
        TextSecondary = "#ACB2BD",
        TextMuted = "#999FAC",
        Border = "#393D44",
        BorderLight = "#33363C",
        Accent = "#E3B880",
        AccentHover = "#E7C293",
        Hover = "#30343B",
        Selected = "#42372C",
        ToolbarBg = "#141518",
        ToolbarText = "#E2E3E5",
        ToolbarIcon = "#E2E3E5",
        ToolbarHover = "#2C2D30",
        Danger = "#F1948D",
        Success = "#8EC2AD",
        ComboBoxBg = "#212327",
        TabBg = "#191B1E",
        TabSelectedBg = "#212327",
        TooltipBg = "#393D44",
        TooltipText = "#F5F1E9",
        // 编辑器
        NoteText = "#DBDDE1",
        NoteBackground = "#212327",
        NoteHeading = "#F5F1E9",
        InlineCodeBg = "#2B2E34",
        InlineCodeFg = "#E3B880",
        CodeBlockBg = "#1E2024",
        CodeBlockBorder = "#393D44",
        QuoteBorder = "#E3B880",
        QuoteText = "#E7C697",
        QuoteBg = "#302D2B",
        NoteLink = "#E3B880",
        NoteHR = "#393D44",
        NoteBullet = "#E3B880",
        CaretColor = "#DBDDE1",
        ContentFontFamily = FontCatalog.DefaultStack,
    };

    /// <summary>Latte 暖咖啡预设，沿用属性默认值以便与新建主题保持一致</summary>
    public static ThemeDefinition LattePreset() => new()
    {
        Name = "Latte",
        Description = "暖咖啡色调，温暖优雅",
        IsBuiltIn = true,
    };

    /// <summary>翰墨书香预设：暖墨纸底、朱砂强调</summary>
    public static ThemeDefinition HanmoShuxiangPreset() => new()
    {
        Name = "翰墨书香",
        Description = "暖墨纸底、朱砂强调，典籍阅读感",
        IsBuiltIn = true,
        BgCanvas = "#FFFDF6",
        Surface = "#F3EEE1",
        SurfaceAlt = "#FAF7ED",
        Text = "#342B22",
        TextSecondary = "#706454",
        TextMuted = "#786955",
        Border = "#DED3BF",
        BorderLight = "#E6DDCC",
        Accent = "#A5332B",
        AccentHover = "#8C2B24",
        Hover = "#F3E9DE",
        Selected = "#F3DDD4",
        ToolbarBg = "#F0E9DC",
        ToolbarText = "#3E3730",
        ToolbarIcon = "#3E3730",
        ToolbarHover = "#DFD8CC",
        Danger = "#B02027",
        Success = "#4B7160",
        ComboBoxBg = "#FFFDF6",
        TabBg = "#F3EEE1",
        TabSelectedBg = "#FFFDF6",
        TooltipBg = "#241F1A",
        TooltipText = "#FFFDF6",
        NoteText = "#342B22",
        NoteBackground = "#FFFDF6",
        NoteHeading = "#241F1A",
        InlineCodeBg = "#F5EFE3",
        InlineCodeFg = "#A5332B",
        CodeBlockBg = "#FAF7ED",
        CodeBlockBorder = "#DED3BF",
        QuoteBorder = "#A5332B",
        QuoteText = "#87362C",
        QuoteBg = "#F9EEE4",
        NoteLink = "#A5332B",
        NoteHR = "#DED3BF",
        NoteBullet = "#A5332B",
        CaretColor = "#342B22",
        ContentFontFamily = FontCatalog.DefaultStack,
    };

    // ===== 转换与应用 =====

    /// <summary>
    /// 将笔记颜色部分转换为 MarkdownTheme（供编辑器使用）
    /// </summary>
    public MarkdownTheme ToMarkdownTheme() => new()
    {
        TextColor = ToBrush(NoteText),
        BackgroundColor = ToBrush(NoteBackground),
        HeadingColor = ToBrush(NoteHeading),
        InlineCodeBackground = ToBrush(InlineCodeBg),
        InlineCodeForeground = ToBrush(InlineCodeFg),
        CodeBlockBackground = ToBrush(CodeBlockBg),
        CodeBlockBorder = ToBrush(CodeBlockBorder),
        QuoteBorderColor = ToBrush(QuoteBorder),
        QuoteTextColor = ToBrush(QuoteText),
        QuoteBackground = ToBrush(QuoteBg),
        LinkColor = ToBrush(NoteLink),
        HorizontalRuleColor = ToBrush(NoteHR),
        BulletColor = ToBrush(NoteBullet),
        CaretColor = ToBrush(CaretColor),
    };

    /// <summary>
    /// 将全局 UI 颜色应用到 App.xaml 资源字典（DynamicResource 自动刷新）
    /// 先自动推导辅助色，再写入所有 Brush
    /// </summary>
    public void ApplyToResources(ResourceDictionary res)
    {
        // 仅更新设置页未开放的辅助色，保留用户选择的工具栏图标色。
        DeriveAuxiliaryColors();

        SetBrush(res, ThemeBrushKeys.BgCanvas, BgCanvas);
        SetBrush(res, ThemeBrushKeys.Surface, Surface);
        SetBrush(res, ThemeBrushKeys.SurfaceAlt, SurfaceAlt);
        SetBrush(res, ThemeBrushKeys.Text, Text);
        SetBrush(res, ThemeBrushKeys.TextSecondary, TextSecondary);
        SetBrush(res, ThemeBrushKeys.TextMuted, TextMuted);
        SetBrush(res, ThemeBrushKeys.Border, Border);
        SetBrush(res, ThemeBrushKeys.BorderLight, BorderLight);
        SetBrush(res, ThemeBrushKeys.Accent, Accent);
        SetBrush(res, ThemeBrushKeys.AccentHover, AccentHover);
        SetBrush(res, ThemeBrushKeys.Hover, Hover);
        SetBrush(res, ThemeBrushKeys.Selected, Selected);
        SetBrush(res, ThemeBrushKeys.ToolbarBg, ToolbarBg);
        SetBrush(res, ThemeBrushKeys.ToolbarText, ToolbarText);
        SetBrush(res, ThemeBrushKeys.ToolbarIcon, ToolbarIcon);
        SetBrush(res, ThemeBrushKeys.ToolbarHover, ToolbarHover);
        SetBrush(res, ThemeBrushKeys.Danger, Danger);
        SetBrush(res, ThemeBrushKeys.Success, Success);
        SetBrush(res, ThemeBrushKeys.ComboBoxBg, ComboBoxBg);
        SetBrush(res, ThemeBrushKeys.TabBg, TabBg);
        SetBrush(res, ThemeBrushKeys.TabSelectedBg, TabSelectedBg);
        SetBrush(res, ThemeBrushKeys.TooltipBg, TooltipBg);
        SetBrush(res, ThemeBrushKeys.TooltipText, TooltipText);

        // 旧版自定义主题的大纲沿用面板底色，避免升级后改变用户的配色。
        SetBrush(res, ThemeBrushKeys.OutlineBg, IsBuiltIn ? SurfaceAlt : Surface);
        SetBrush(res, ThemeBrushKeys.OnAccent, ForegroundFor(Accent));
        SetBrush(res, ThemeBrushKeys.OnAccentHover, ForegroundFor(AccentHover));
        SetBrush(res, ThemeBrushKeys.OnDanger, ForegroundFor(Danger));
        SetBrush(res, ThemeBrushKeys.OnSuccess, ForegroundFor(Success));
        SetBrush(res, ThemeBrushKeys.OnTextSecondary, ForegroundFor(TextSecondary));

        // 工具栏与状态栏可能一深一浅，连接入口单独适配工具栏底色。
        SetBrush(res, ThemeBrushKeys.ToolbarSuccess, ToolbarStatusColor(Success));
        SetBrush(res, ThemeBrushKeys.ToolbarDanger, ToolbarStatusColor(Danger));
        SetBrush(res, ThemeBrushKeys.ToolbarAccent, ToolbarStatusColor(Accent));
    }

    /// <summary>
    /// 根据核心色自动推导辅助色（浅色/深色工具栏分别处理）
    /// </summary>
    private void DeriveAuxiliaryColors()
    {
        BorderLight = BlendHex(Border, BgCanvas, 0.75);

        // 沿着前景与底色的对比方向加深或提亮，避免暗色主题的强调色变灰。
        AccentHover = GetLuminance(Accent) > GetLuminance(BgCanvas)
            ? LightenHex(Accent, 0.15)
            : DarkenHex(Accent, 0.15);
        var hoverWeight = GetLuminance(ToolbarBg) > GetLuminance(ToolbarIcon) ? 0.09 : 0.12;
        ToolbarHover = BlendHex(ToolbarIcon, ToolbarBg, hoverWeight);
    }

    /// <summary>按实色背景选择对比度至少为 4.5:1 的按钮文字，浅底优先用暖黑。</summary>
    private static string ForegroundFor(string background)
    {
        const string warmBlack = "#211D19";
        var luminance = GetLuminance(background);
        if (Contrast(luminance, GetLuminance(warmBlack)) >= 4.5)
        {
            return warmBlack;
        }

        return Contrast(luminance, 1) >= 4.5 ? "#FFFFFF" : "#000000";
    }

    /// <summary>保留状态色的色相，仅在常态或悬停对比不足时向高对比前景色靠拢。</summary>
    private string ToolbarStatusColor(string status)
    {
        double background = GetLuminance(ToolbarBg);
        double hover = GetLuminance(ToolbarHover);
        string target = ForegroundFor(ToolbarHover);
        for (int step = 0; step < 10; step++)
        {
            string candidate = step == 0 ? status : BlendHex(target, status, step / 10.0);
            double luminance = GetLuminance(candidate);
            if (Contrast(luminance, background) >= 4.5 && Contrast(luminance, hover) >= 4.5)
            {
                return candidate;
            }
        }

        return target;
    }

    /// <summary>计算两个线性相对亮度之间的对比度。</summary>
    private static double Contrast(double a, double b) =>
        (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    // ===== JSON 持久化 =====

    /// <summary>
    /// 保存用户主题到 JSON 文件
    /// </summary>
    public void SaveToFile(string directory)
    {
        Directory.CreateDirectory(directory);

        var path = Path.Combine(directory, $"{SanitizeFileName(Name)}.json");
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    /// <summary>
    /// 从 JSON 文件加载主题
    /// </summary>
    public static ThemeDefinition? LoadFromFile(string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<ThemeDefinition>(json);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 创建当前主题的深拷贝（用于"从预设复制"功能）
    /// </summary>
    public ThemeDefinition Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<ThemeDefinition>(json)!;
    }

    // ===== 辅助方法 =====

    private static SolidColorBrush ToBrush(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        res[key] = new SolidColorBrush(color);
    }

    // ===== 颜色工具方法 =====

    private static (byte R, byte G, byte B) ParseHex(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        return (c.R, c.G, c.B);
    }

    private static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>
    /// 混合两个 hex 颜色，factor 表示 a 的权重（0~1）
    /// </summary>
    private static string BlendHex(string a, string b, double factor)
    {
        var (ar, ag, ab) = ParseHex(a);
        var (br, bg, bb) = ParseHex(b);
        return ToHex(
            (byte)(ar * factor + br * (1 - factor)),
            (byte)(ag * factor + bg * (1 - factor)),
            (byte)(ab * factor + bb * (1 - factor)));
    }

    /// <summary>加深颜色，amount 为加深比例（0~1）</summary>
    private static string DarkenHex(string hex, double amount)
    {
        var (r, g, b) = ParseHex(hex);
        var f = 1 - amount;
        return ToHex((byte)(r * f), (byte)(g * f), (byte)(b * f));
    }

    /// <summary>提亮颜色，amount 为提亮比例（0~1）</summary>
    private static string LightenHex(string hex, double amount)
    {
        var (r, g, b) = ParseHex(hex);
        return ToHex(
            (byte)Math.Min(255, r + (255 - r) * amount),
            (byte)Math.Min(255, g + (255 - g) * amount),
            (byte)Math.Min(255, b + (255 - b) * amount));
    }

    /// <summary>计算相对亮度（0~1）</summary>
    private static double GetLuminance(string hex)
    {
        // WPF 的 ScRGB 分量已是线性值，不能直接对 sRGB 字节加权。
        var color = (Color)ColorConverter.ConvertFromString(hex);
        return 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Join("_", name.Split(invalid, StringSplitOptions.RemoveEmptyEntries));
    }
}
