using System.IO;

namespace BiSheng.Client.Core.Services;

/// <summary>
/// 客户端用户数据目录，与程序安装目录分离，以便覆盖更新时不丢失笔记与凭据。
/// 默认沿用桌面端位置（%LocalAppData%\BiSheng\Latte）；移动端等宿主须在首次访问任何路径前
/// 调用 <see cref="ConfigureRoot"/> 指向应用私有目录。
/// </summary>
public static class ClientAppPaths
{
    /// <summary>宿主配置的根目录；null 表示使用桌面端默认位置</summary>
    private static string? _configuredRoot;

    /// <summary>测试专用：覆盖用户数据根目录（优先级高于宿主配置）</summary>
    internal static string? RootOverrideForTests { get; set; }

    /// <summary>桌面端默认用户数据根目录（%LocalAppData%\BiSheng\Latte）</summary>
    public static string DefaultRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BiSheng",
            "Latte");

    /// <summary>用户数据根目录</summary>
    public static string Root => RootOverrideForTests ?? _configuredRoot ?? DefaultRoot;

    /// <summary>
    /// 由宿主指定用户数据根目录（应用启动早期调用一次）。
    /// 运行中切换会导致数据库、配置与图片分散在不同目录，因此不提供重置。
    /// </summary>
    /// <param name="root">可写的应用私有目录</param>
    public static void ConfigureRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("用户数据根目录不能为空", nameof(root));
        }

        _configuredRoot = Path.GetFullPath(root);
    }

    /// <summary>运行中的 local.db</summary>
    public static string DatabaseFile => Path.Combine(Root, "local.db");

    /// <summary>同步凭据 config.json</summary>
    public static string ConfigFile => Path.Combine(Root, "config.json");

    /// <summary>笔记图片目录</summary>
    public static string ImagesDirectory => Path.Combine(Root, "images");

    /// <summary>应用日志目录</summary>
    public static string LogDirectory => Path.Combine(Root, "log");

    /// <summary>默认 local.db 备份目录</summary>
    public static string BackupDirectory => Path.Combine(Root, "backups");

    /// <summary>确保用户数据根目录存在</summary>
    public static void EnsureRoot()
    {
        Directory.CreateDirectory(Root);
    }

    /// <summary>规范化路径后比较是否为同一目录</summary>
    public static bool IsSameDirectory(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }

        var na = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var nb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }
}
