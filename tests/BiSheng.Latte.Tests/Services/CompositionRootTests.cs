using BiSheng.Client.Core.DependencyInjection;
using BiSheng.Client.Core.Platform;
using BiSheng.Latte.DependencyInjection;
using BiSheng.Latte.Platform;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiSheng.Latte.Tests.Services;

/// <summary>
/// 组合根：核心库 + 桌面平台适配拆分后，服务图仍须完整可解析。
/// 仅做 ValidateOnBuild 校验，不实例化 AuthService 等会读取真实用户目录的单例。
/// </summary>
public class CompositionRootTests
{
    /// <summary>Latte 完整服务图通过构建期校验</summary>
    [Fact]
    public void AddBiShengLatte_ValidatesOnBuild()
    {
        using var provider = new ServiceCollection()
            .AddBiShengLatte()
            .BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

        Assert.IsType<DpapiSecretProtector>(provider.GetRequiredService<ISecretProtector>());
        Assert.IsType<WpfUiDispatcher>(provider.GetRequiredService<IUiDispatcher>());
    }

    /// <summary>宿主未注册凭据加密实现时必须构建失败，杜绝 API Key 明文落盘</summary>
    [Fact]
    public void AddBiShengClientCore_WithoutSecretProtector_FailsValidation()
    {
        var services = new ServiceCollection()
            .AddBiShengClientCore();
        services.AddSingleton<IUiDispatcher>(InlineUiDispatcher.Instance);

        Assert.ThrowsAny<Exception>(() => services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true
        }));
    }
}
