namespace NetLens.Kernel.Models;

/// <summary>
/// 字节查看器的来源（UI 规范 §24.2（2））。每个来源有各自的 0 偏移含义，不可用时由上层返回原因而不是伪数据（B4）。
/// </summary>
public enum ByteViewSource
{
    /// <summary>抓到的原始帧；0 = 帧起点。</summary>
    RawFrame,

    /// <summary>去掉链路/IP/传输头之后的 TCP/UDP 载荷；0 = 传输头之后。</summary>
    TransportPayload,

    /// <summary>TCP 重组流中该包贡献的字节区间；0 = 该包所在方向的流起点（仅 TCP，流内偏移见 <c>SourceNote</c>）。</summary>
    ReassembledStream,

    /// <summary>已授权解密后的应用层明文（默认关闭，需显式开启；当前未接入）。</summary>
    DecryptedAppLayer,

    /// <summary>改包干跑后的字节（仅改包工作台由 <c>ModificationService.Preview</c> 提供；当前未接入）。</summary>
    ModifiedPreview,
}
