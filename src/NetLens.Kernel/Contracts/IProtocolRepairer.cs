namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// 单层协议一致性修复器扩展点（主文档 §13.4.2）：改包算子应用后按 <see cref="Order"/> 升序（内层 → 外层）链式运行，
/// 负责重算长度/校验和、修正 HTTP 分帧，或在原始平面无法安全变长时给出 Blocker。
/// </summary>
public interface IProtocolRepairer
{
    /// <summary>修复器 ID（进入 <see cref="ModificationPreview.AppliedRepairers"/> 与 <see cref="ModificationIssue.RepairerId"/>）。</summary>
    string Id { get; }

    /// <summary>负责的协议层。</summary>
    ProtocolId Protocol { get; }

    /// <summary>执行顺序（小值先；L7=100、L4=200、L3=300、TLS=90）。</summary>
    int Order { get; }

    /// <summary>判断当前帧是否需要本修复器处理。</summary>
    /// <param name="ctx">修复上下文。</param>
    bool CanRepair(in RepairContext ctx);

    /// <summary>执行修复（不得修改 <see cref="RepairContext.OriginalFrame"/>）。</summary>
    /// <param name="ctx">修复上下文。</param>
    RepairResult Repair(in RepairContext ctx);
}
