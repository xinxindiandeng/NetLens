namespace NetLens.Kernel.Models;

/// <summary>抓包模式（MVP 子集：离线文件与实时源）。</summary>
public enum CaptureMode
{
    FileImport,
    Interface,
    Application,
    Proxy,
    Tunnel,
    Remote,
    Mobile,
}
