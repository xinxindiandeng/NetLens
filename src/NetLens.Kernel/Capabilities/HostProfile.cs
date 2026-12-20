namespace NetLens.Kernel.Capabilities;

/// <summary>宿主形态（主文档 §3.4；能力判定只经 HostProfile + RuntimeCapabilities）。</summary>
public enum HostProfile
{
    Desktop,
    Cli,
    Agent,
    Mcp,
    WebConsole,
    MobileAndroid,
    MobileIos,
    CoreHost,
    PluginHost,
}
