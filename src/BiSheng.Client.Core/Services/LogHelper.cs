using System.Globalization;
using BiSheng.Client.Core.Platform;

namespace BiSheng.Client.Core.Services;

/// <summary>
/// 日志工具类：核心库统一的静态日志入口，实际输出由宿主通过 <see cref="UseSink"/> 注入。
///
/// 桌面端在启动时挂接 NLog 文件后端；未配置时（如单元测试）日志被静默丢弃。
///
/// 使用方式：
/// LogHelper.Info("同步完成");
/// LogHelper.Error("上传失败", ex);
/// </summary>
public static class LogHelper
{
    private static volatile ILogSink _sink = NullLogSink.Instance;

    /// <summary>
    /// 设置日志后端（应用启动时调用一次）；传 null 恢复为丢弃。
    /// </summary>
    /// <param name="sink">宿主提供的日志后端</param>
    public static void UseSink(ILogSink? sink)
    {
        _sink = sink ?? NullLogSink.Instance;
    }

    // ===== 日志方法 =====

    public static void Trace(string message) => Write(ClientLogLevel.Trace, message, null);

    public static void Trace(string format, params object[] args) => Write(ClientLogLevel.Trace, Format(format, args), null);

    public static void Debug(string message) => Write(ClientLogLevel.Debug, message, null);

    public static void Info(string message) => Write(ClientLogLevel.Info, message, null);

    public static void Warn(string message) => Write(ClientLogLevel.Warn, message, null);

    public static void Error(string message, Exception? exception = null) => Write(ClientLogLevel.Error, message, exception);

    public static void Fatal(string message, Exception? exception = null) => Write(ClientLogLevel.Fatal, message, exception);

    /// <summary>
    /// 带格式化参数的日志（如 LogHelper.Info("同步完成，共 {0} 条", count)）
    /// </summary>
    public static void Info(string format, params object[] args) => Write(ClientLogLevel.Info, Format(format, args), null);

    public static void Warn(string format, params object[] args) => Write(ClientLogLevel.Warn, Format(format, args), null);

    public static void Debug(string format, params object[] args) => Write(ClientLogLevel.Debug, Format(format, args), null);

    /// <summary>写入后端；后端异常一律吞掉，日志失败不得中断业务</summary>
    private static void Write(ClientLogLevel level, string message, Exception? exception)
    {
        try
        {
            _sink.Write(level, message, exception);
        }
        catch
        {
            /* 日志后端故障时静默丢弃 */
        }
    }

    /// <summary>
    /// 按 {0} 位置占位符格式化；模板与参数不匹配时退化为原文 + 参数列表，避免因日志抛出 FormatException。
    /// </summary>
    private static string Format(string format, object[] args)
    {
        if (args == null || args.Length == 0)
        {
            return format;
        }

        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }
        catch (FormatException)
        {
            return format + " | " + string.Join(", ", args);
        }
    }
}
