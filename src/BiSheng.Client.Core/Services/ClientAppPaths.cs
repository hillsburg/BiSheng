using System.IO;

namespace BiSheng.Client.Core.Services;

/// <summary>
/// 客户端用户数据目录，与程序安装目录分离，以便覆盖更新时不丢失笔记与凭据。
/// 默认沿用桌面端位置（%LocalAppData%\BiSheng\Latte）；移动端等宿主须在首次访问任何路径前
/// 调用 <see cref="ConfigureRoot"/> 指向应用私有目录。
/// </summary>
public static class ClientAppPaths
{
    /// <summary>首次配置或读取后固定根目录，避免不同服务访问不同的数据位置</summary>
    private static readonly ClientRootConfiguration RootConfiguration = new(() => DefaultRoot);

    /// <summary>测试专用：覆盖用户数据根目录（优先级高于宿主配置）</summary>
    internal static string? RootOverrideForTests { get; set; }

    /// <summary>桌面端默认用户数据根目录（%LocalAppData%\BiSheng\Latte）</summary>
    public static string DefaultRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BiSheng",
            "Latte");

    /// <summary>用户数据根目录</summary>
    public static string Root => RootOverrideForTests ?? RootConfiguration.Root;

    /// <summary>
    /// 由宿主指定用户数据根目录（应用启动早期调用一次）。
    /// 首次配置或读取后禁止切换目录；重复配置同一目录允许幂等调用。
    /// </summary>
    /// <param name="root">可写的应用私有目录</param>
    public static void ConfigureRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("用户数据根目录不能为空", nameof(root));
        }

        RootConfiguration.Configure(root);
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

/// <summary>根目录的一次性配置状态；独立封装以便测试不改变进程级数据目录。</summary>
internal sealed class ClientRootConfiguration
{
    private readonly object _gate = new();
    private readonly Func<string> _defaultRoot;
    private string? _root;

    internal ClientRootConfiguration(Func<string> defaultRoot)
    {
        _defaultRoot = defaultRoot;
    }

    /// <summary>第一次读取即固定默认目录，与配置操作共用锁以避免启动竞争。</summary>
    internal string Root
    {
        get
        {
            lock (_gate)
            {
                return _root ??= Normalize(_defaultRoot());
            }
        }
    }

    /// <summary>允许同目录重复配置，拒绝改变已选定的数据目录。</summary>
    internal void Configure(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("用户数据根目录不能为空", nameof(root));
        }

        var normalized = Normalize(root);
        lock (_gate)
        {
            // Android 等系统的目录区分大小写，不可沿用 Windows 的比较规则。
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (_root != null && !string.Equals(_root, normalized, comparison))
            {
                throw new InvalidOperationException("用户数据根目录已固定，不能在运行中切换。");
            }

            _root = normalized;
        }
    }

    private static string Normalize(string root) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
}