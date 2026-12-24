namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// HTTP/2 修复器（Order=100，主文档 §13.4.2）：原始平面直接改 HTTP/2 载荷（含明文 h2 前言）且长度变化时拒绝
/// （<c>MOD.H2_RAW_UNSUPPORTED</c>），定长替换放行；<see cref="AppPlaneOnly"/>=false 表示调用方声明应用平面
/// （由代理 <c>Http2ClientCodec</c> 重分帧 / HPACK 重编码），修复器放行不改字节。
/// </summary>
public sealed class Http2Repairer : IProtocolRepairer
{
    /// <summary>构造 HTTP/2 修复器。</summary>
    /// <param name="appPlaneOnly">是否只允许应用平面变长（true 时原始平面变长一律拒绝）。</param>
    public Http2Repairer(bool appPlaneOnly = true)
    {
        AppPlaneOnly = appPlaneOnly;
    }

    /// <inheritdoc />
    public string Id => "Http2Repairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Http2;

    /// <inheritdoc />
    public int Order => 100;

    /// <summary>是否只允许应用平面变长。</summary>
    public bool AppPlaneOnly { get; }

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout))
        {
            return false;
        }

        if (ctx.TopProtocol == ProtocolId.Http2)
        {
            return true;
        }

        var payload = layout.Payload(ctx.MutableFrame);
        return payload.Length >= 24 && payload[..24].SequenceEqual("PRI * HTTP/2.0\r\n\r\nSM\r\n\r\n"u8);
    }

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!ctx.IsLengthChanged || !AppPlaneOnly)
        {
            return RepairResult.Unchanged();
        }

        return RepairResult.Issue(
            ModificationIssueSeverity.Blocker,
            Id,
            "MOD.H2_RAW_UNSUPPORTED",
            $"原始平面 HTTP/2 载荷不可变长（Δ={ctx.LengthDelta}），已拒绝。",
            "改用定长替换，或走应用平面（代理解密后由 Http2ClientCodec 重分帧 / HPACK 重编码）。");
    }
}
