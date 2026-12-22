namespace NetLens.Kernel.Boundary;

using NetLens.Kernel.Capabilities;

/// <summary>可拆分组件清单（组合根注册；主文档 §3.7.1）。</summary>
/// <param name="Id">组件 ID。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Kind">组件类型。</param>
/// <param name="ExecutableName">可执行文件名。</param>
/// <param name="Hosts">适配的宿主形态。</param>
/// <param name="LoadTrigger">模块加载时机。</param>
/// <param name="PreferredBinding">首选绑定方式。</param>
/// <param name="ContractName">契约名。</param>
/// <param name="ContractMajor">契约主版本。</param>
/// <param name="MinMinor">最低次版本。</param>
/// <param name="Capabilities">能力集合。</param>
/// <param name="Limits">资源上限。</param>
/// <param name="Restart">重启策略。</param>
/// <param name="IdleUnload">空闲卸载时间。</param>
/// <param name="Optional">是否可选组件。</param>
/// <param name="RequiresElevation">是否需要提权。</param>
public sealed record HostedComponentDescriptor(
    string Id,
    string DisplayName,
    HostedComponentKind Kind,
    string ExecutableName,
    HostProfile[] Hosts,
    ModuleLoadTrigger LoadTrigger,
    BindingMode PreferredBinding,
    string ContractName,
    int ContractMajor,
    int MinMinor,
    IReadOnlySet<string> Capabilities,
    WorkerLimits Limits,
    RestartPolicy Restart,
    TimeSpan IdleUnload,
    bool Optional,
    bool RequiresElevation)
{
    /// <summary>该组件是否支持指定宿主形态。</summary>
    /// <param name="host">宿主形态。</param>
    public bool Supports(HostProfile host) => Array.IndexOf(Hosts, host) >= 0;
}
