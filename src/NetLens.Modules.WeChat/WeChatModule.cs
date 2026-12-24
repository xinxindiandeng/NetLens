namespace NetLens.Modules.WeChat;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 微信与小程序模块（M23）装配入口：可选懒加载，不阻断启动（未授权时服务门面返回 <c>WX-2005</c>）。
/// 模块只依赖 <c>NetLens.Kernel</c>，产物只写用户工作区 <c>data/wechat</c>（只读解包、不重打包）。
/// </summary>
public sealed class WeChatModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "wechat",
        "微信与小程序模块（wxapkg 解包 / V1MMWX 解密）",
        "NetLens.Modules.WeChat",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 150);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}
