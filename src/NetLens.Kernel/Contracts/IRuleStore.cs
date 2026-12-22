namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>规则存储契约：原子快照、增删改、校验与重载；实现负责线程安全与持久化策略。</summary>
public interface IRuleStore
{
    /// <summary>返回当前规则快照（按优先级降序、再按名称的稳定顺序）。</summary>
    IReadOnlyList<RuleDefinition> Snapshot();

    /// <summary>新增或按 <see cref="RuleDefinition.Id"/> 覆盖规则。</summary>
    /// <param name="rule">规则定义。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask UpsertAsync(RuleDefinition rule, CancellationToken ct);

    /// <summary>按 ID 删除规则（不存在时为空操作）。</summary>
    /// <param name="id">规则 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask DeleteAsync(Guid id, CancellationToken ct);

    /// <summary>校验规则，返回错误说明列表（空表示通过）。</summary>
    /// <param name="rule">规则定义。</param>
    /// <param name="ct">取消令牌。</param>
    Task<IReadOnlyList<string>> ValidateAsync(RuleDefinition rule, CancellationToken ct);

    /// <summary>从持久化来源重新加载规则（内存实现为空操作）。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask ReloadAsync(CancellationToken ct);
}
