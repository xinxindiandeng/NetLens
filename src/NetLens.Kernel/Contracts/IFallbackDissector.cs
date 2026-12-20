namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 未知协议兜底解析契约：内置解析链在传输层/链路层之后无法继续（剩余载荷未知）时，
/// 管线在 <see cref="DissectionOptions.EnableTSharkFallback"/> 开启且已注册兜底实现的前提下尝试调用。
/// 兜底是可选增强：失败返回 <c>false</c> 时管线保持原有未知/载荷结果，绝不阻断主解析链路。
/// </summary>
public interface IFallbackDissector
{
    /// <summary>兜底解析器元数据（FilterName 建议使用外部工具标识，如 <c>tshark</c>；Priority 大于内置解析器）。</summary>
    DissectorMetadata Metadata { get; }

    /// <summary>当前帧是否值得尝试兜底（例如载荷非空、外部进程可用、熔断未打开）。</summary>
    bool CanDissect(in DissectionContext context);

    /// <summary>
    /// 尝试用外部解析器解析当前未知载荷。
    /// </summary>
    /// <param name="context">上下文：<see cref="DissectionContext.Frame"/> 为整包字节，<c>Offset/Length</c> 为未知载荷切片，<c>LinkType</c> 为链路类型。</param>
    /// <param name="result">成功时输出兜底节点（<c>Node.Id == ProtocolId.Unknown</c> 视为“未发现新协议”，管线仍按未解析处理）。</param>
    /// <returns>发现并解析出新的协议层返回 <c>true</c>；外部工具不可用/失败/未识别返回 <c>false</c>。</returns>
    bool TryDissect(in DissectionContext context, out DissectionResult result);
}
