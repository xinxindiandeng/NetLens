namespace NetLens.Modules.Capture;

/// <summary>抓包读取的硬上限（防止坏文件/恶意长度导致内存失控）。</summary>
internal static class CaptureLimits
{
    /// <summary>单个包允许的最大字节数（16 MB）。</summary>
    public const int MaxPacketBytes = 16 * 1024 * 1024;

    /// <summary>单个块允许的最大字节数（64 MB）。</summary>
    public const int MaxBlockBytes = 64 * 1024 * 1024;
}
