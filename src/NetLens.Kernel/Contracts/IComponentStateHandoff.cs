namespace NetLens.Kernel.Contracts;

/// <summary>有状态组件的热插拔状态交接（可选实现；主文档 §3.8.2）。</summary>
public interface IComponentStateHandoff
{
    /// <summary>状态 schema 版本（必须相等才允许交接）。</summary>
    int StateSchemaVersion { get; }

    /// <summary>导出当前状态。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<ReadOnlyMemory<byte>> ExportStateAsync(CancellationToken ct);

    /// <summary>导入状态。</summary>
    /// <param name="state">状态字节。</param>
    /// <param name="ct">取消令牌。</param>
    Task ImportStateAsync(ReadOnlyMemory<byte> state, CancellationToken ct);
}
