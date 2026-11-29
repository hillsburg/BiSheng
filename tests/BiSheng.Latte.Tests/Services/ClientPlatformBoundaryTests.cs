using System.IO;
using BiSheng.Client.Core.Platform;
using BiSheng.Latte.Platform;
using System.Windows.Threading;

namespace BiSheng.Latte.Tests.Services;

/// <summary>验证跨平台边界：路径不可漂移，展示通知须通过宿主调度器。</summary>
public sealed class ClientPlatformBoundaryTests
{
    /// <summary>配置根目录可以幂等重复，但不能切换到其他数据目录。</summary>
    [Fact]
    public void RootConfiguration_RejectsSwitchAfterConfiguration()
    {
        var first = Path.Combine(Path.GetTempPath(), "bisheng-root-a");
        var state = new ClientRootConfiguration(() => first);
        state.Configure(first);
        state.Configure(Path.Combine(first, "."));
        Assert.Equal(Path.GetFullPath(first), state.Root);
        Assert.Throws<InvalidOperationException>(() =>
            state.Configure(Path.Combine(Path.GetTempPath(), "bisheng-root-b")));
        Assert.Equal(Path.GetFullPath(first), state.Root);
    }

    /// <summary>服务首次读取默认路径后，晚到的宿主配置不能悄悄切换目录。</summary>
    [Fact]
    public void RootConfiguration_RejectsSwitchAfterFirstRead()
    {
        var first = Path.Combine(Path.GetTempPath(), "bisheng-root-a");
        var state = new ClientRootConfiguration(() => first);
        Assert.Equal(Path.GetFullPath(first), state.Root);
        Assert.Throws<InvalidOperationException>(() =>
            state.Configure(Path.Combine(Path.GetTempPath(), "bisheng-root-b")));
    }

    /// <summary>空配置失败后仍允许宿主设置有效目录。</summary>
    [Fact]
    public void RootConfiguration_InvalidInputDoesNotFreezeRoot()
    {
        var state = new ClientRootConfiguration(() => throw new InvalidOperationException());
        Assert.Throws<ArgumentException>(() => state.Configure(" "));
        var root = Path.Combine(Path.GetTempPath(), "bisheng-root-a");
        state.Configure(root);
        Assert.Equal(Path.GetFullPath(root), state.Root);
    }

    /// <summary>不同调用模式分别走直接执行、异步排队与同步调度。</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Publish_UsesHostDispatchPolicy(bool hasAccess, bool wait)
    {
        var dispatcher = new RecordingDispatcher(hasAccess);
        var model = new NavigationReadModel(dispatcher);
        NavigationProjectionUpdate? received = null;
        model.Changed += update => received = update;
        model.Publish(NavigationProjectionUpdate.Filter, wait);

        if (hasAccess)
        {
            Assert.Equal(0, dispatcher.PostCount);
            Assert.Equal(0, dispatcher.SendCount);
        }
        else if (wait)
        {
            Assert.Equal(1, dispatcher.SendCount);
            Assert.Equal(0, dispatcher.PostCount);
            Assert.Equal(TimeSpan.FromSeconds(30), dispatcher.Timeout);
        }
        else
        {
            Assert.Equal(1, dispatcher.PostCount);
            Assert.Equal(0, dispatcher.SendCount);
            Assert.Null(received);
            dispatcher.Pending!();
        }

        Assert.Same(NavigationProjectionUpdate.Filter, received);
    }

    /// <summary>真实 WPF 消息泵上验证后台发布，确保回调回到 UI 线程。</summary>
    [WpfFact]
    public async Task Publish_FromBackgroundThread_UsesWpfDispatcher()
    {
        var uiThread = Environment.CurrentManagedThreadId;
        var dispatcher = new WpfUiDispatcher(Dispatcher.CurrentDispatcher);
        foreach (var wait in new[] { false, true })
        {
            var model = new NavigationReadModel(dispatcher);
            var delivered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            model.Changed += _ => delivered.TrySetResult(Environment.CurrentManagedThreadId);
            await Task.Run(() =>
            {
                Assert.False(dispatcher.CheckAccess());
                model.Publish(NavigationProjectionUpdate.Filter, wait);
                if (wait)
                {
                    // 同步投递返回前，展示回调必须已经执行。
                    Assert.True(delivered.Task.IsCompleted);
                }
            }).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(uiThread, await delivered.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        }
    }

    /// <summary>可控队列明确区分 Post 与 Send，避免直执行调度器掩盖分支错误。</summary>
    private sealed class RecordingDispatcher(bool hasAccess) : IUiDispatcher
    {
        public int PostCount { get; private set; }
        public int SendCount { get; private set; }
        public TimeSpan Timeout { get; private set; }
        public Action? Pending { get; private set; }

        public bool CheckAccess() => hasAccess;

        public void Post(Action action)
        {
            PostCount++;
            Pending = action;
        }

        public void Send(Action action, TimeSpan timeout)
        {
            SendCount++;
            Timeout = timeout;
            action();
        }
    }
}