using System.IO;
using BiSheng.Client.Core.Platform;
using BiSheng.Client.Core.Services;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace BiSheng.Latte.Platform;

/// <summary>
/// 桌面端日志初始化：配置 NLog 文件输出并挂接到核心库 <see cref="LogHelper"/>。
///
/// 日志输出到用户数据目录下的 log 文件夹：
/// - log/app-{date}.log   —— 所有级别（Trace ~ Fatal）
/// - log/error-{date}.log —— 仅 Error 和 Fatal
/// </summary>
public static class LatteLogging
{
    private static bool _initialized;

    /// <summary>
    /// 初始化 NLog 配置（在应用启动时调用一次）
    /// 日志目录：%LocalAppData%\BiSheng\Latte\log\
    /// </summary>
    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        ClientAppPaths.EnsureRoot();
        var logDir = ClientAppPaths.LogDirectory;
        if (!Directory.Exists(logDir))
        {
            Directory.CreateDirectory(logDir);
        }

        var config = new LoggingConfiguration();

        // 通用日志文件：所有级别
        var allFileTarget = new FileTarget("allFile")
        {
            FileName = Path.Combine(logDir, "app-${shortdate}.log"),
            Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${message} ${exception:format=tostring}",
            Encoding = System.Text.Encoding.UTF8,
            ArchiveEvery = FileArchivePeriod.Day,
            MaxArchiveFiles = 30
        };

        // 错误日志文件：仅 Error + Fatal
        var errorFileTarget = new FileTarget("errorFile")
        {
            FileName = Path.Combine(logDir, "error-${shortdate}.log"),
            Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${message} ${exception:format=tostring}",
            Encoding = System.Text.Encoding.UTF8,
            ArchiveEvery = FileArchivePeriod.Day,
            MaxArchiveFiles = 30
        };

        config.AddTarget(allFileTarget);
        config.AddTarget(errorFileTarget);

        // 所有级别 → 通用日志
        config.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Trace, allFileTarget));

        // Error 及以上 → 错误日志
        config.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Error, errorFileTarget));

        LogManager.Configuration = config;
        LogHelper.UseSink(new NLogSink(LogManager.GetLogger("BiSheng.Latte")));
    }

    /// <summary>
    /// 关闭 NLog，刷新缓冲区（在应用退出时调用）
    /// </summary>
    public static void Shutdown()
    {
        LogManager.Shutdown();
    }

    /// <summary>核心库日志 → NLog Logger 的适配器</summary>
    private sealed class NLogSink : ILogSink
    {
        private readonly Logger _logger;

        public NLogSink(Logger logger)
        {
            _logger = logger;
        }

        /// <inheritdoc />
        public void Write(ClientLogLevel level, string message, Exception? exception)
        {
            var nlogLevel = level switch
            {
                ClientLogLevel.Trace => NLog.LogLevel.Trace,
                ClientLogLevel.Debug => NLog.LogLevel.Debug,
                ClientLogLevel.Info => NLog.LogLevel.Info,
                ClientLogLevel.Warn => NLog.LogLevel.Warn,
                ClientLogLevel.Error => NLog.LogLevel.Error,
                _ => NLog.LogLevel.Fatal
            };

            // 消息已在核心库完成格式化，用 {0} 包裹避免其中的花括号被 NLog 再次当作模板解析
            _logger.Log(nlogLevel, exception, "{0}", message);
        }
    }
}
