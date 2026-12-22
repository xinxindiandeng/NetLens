namespace NetLens.Kernel.Boundary;

/// <summary>被托管组件类型（主文档 §3.7.1）。</summary>
public enum HostedComponentKind
{
    /// <summary>Worker 进程。</summary>
    Worker,

    /// <summary>特权 Helper。</summary>
    PrivilegedHelper,

    /// <summary>插件宿主。</summary>
    PluginHost,

    /// <summary>外部工具。</summary>
    ExternalTool,

    /// <summary>远程代理。</summary>
    RemoteAgent,
}
