namespace BiSheng.Client.Core.Platform;

/// <summary>客户端日志级别（与 NLog 等后端一一映射）</summary>
public enum ClientLogLevel
{
    /// <summary>最细粒度跟踪</summary>
    Trace,

    /// <summary>调试信息</summary>
    Debug,

    /// <summary>常规运行信息</summary>
    Info,

    /// <summary>可恢复的异常情况</summary>
    Warn,

    /// <summary>操作失败</summary>
    Error,

    /// <summary>致命错误（通常伴随进程退出）</summary>
    Fatal
}

/// <summary>
/// 日志输出后端：由宿主提供（桌面端写 NLog 文件，移动端写 logcat 等）。
/// 实现方不得抛出异常，日志失败不应影响业务流程。
/// </summary>
public interface ILogSink
{
    /// <summary>写入一条已格式化的日志</summary>
    /// <param name="level">日志级别</param>
    /// <param name="message">最终消息文本（已完成占位符替换）</param>
    /// <param name="exception">关联异常，可为 null</param>
    void Write(ClientLogLevel level, string message, Exception? exception);
}

/// <summary>丢弃所有日志的空后端：宿主未配置时的默认值（如单元测试）</summary>
public sealed class NullLogSink : ILogSink
{
    /// <summary>共享实例</summary>
    public static NullLogSink Instance { get; } = new();

    /// <inheritdoc />
    public void Write(ClientLogLevel level, string message, Exception? exception)
    {
    }
}
