using System.Reflection;

namespace BiSheng.Client.Core.Services;

/// <summary>
/// 客户端产品版本（来自宿主程序集的 InformationalVersion / Version）。
/// 版本号用于服务端兼容性校验（X-Client-Version）与备份元数据，必须反映宿主应用而非核心库，
/// 因此宿主应在启动时调用 <see cref="UseProductAssembly"/>。
/// </summary>
public static class ClientAppVersion
{
    /// <summary>宿主应用程序集；未配置时回退到入口程序集</summary>
    private static Assembly? _productAssembly;

    /// <summary>指定承载产品版本号的宿主程序集</summary>
    /// <param name="assembly">宿主应用程序集（如 Latte / Android App）</param>
    public static void UseProductAssembly(Assembly assembly)
    {
        _productAssembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
    }

    /// <summary>界面、兼容性校验与备份元数据使用的版本号（去除 +commit 元数据）</summary>
    public static string DisplayVersion
    {
        get
        {
            var asm = _productAssembly
                ?? Assembly.GetEntryAssembly()
                ?? typeof(ClientAppVersion).Assembly;
            var informational = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                var plus = informational.IndexOf('+');
                return plus >= 0 ? informational[..plus] : informational;
            }

            var version = asm.GetName().Version;
            return version == null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }
}
