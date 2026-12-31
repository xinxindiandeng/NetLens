namespace NetLens.Services.Query;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;

/// <summary>单包检视结果：存储中的包记录与按需重放解析得到的协议树。</summary>
public sealed record PacketInspection(PacketRecord Record, DissectedPacket? Dissection);

/// <summary>单包检视服务：按包 ID 读取记录，并在缓冲可用时重放解析以提供协议树（不改变存储）。</summary>
public sealed class PacketInspectionService
{
    private readonly ISessionStore _store;
    private readonly DissectorPipeline _pipeline;

    /// <summary>构造检视服务。</summary>
    public PacketInspectionService(ISessionStore store, DissectorPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pipeline);
        _store = store;
        _pipeline = pipeline;
    }

    /// <summary>会话存储（同程序集的字节视图服务重放流包时复用同一读入口，不新增依赖）。</summary>
    internal ISessionStore Store => _store;

    /// <summary>解析管线（重放流包 TCP 层时复用，保证与检视口径一致）。</summary>
    internal DissectorPipeline Pipeline => _pipeline;

    /// <summary>按包 ID 检视；包不存在返回 <c>null</c>。</summary>
    public async ValueTask<PacketInspection?> InspectAsync(long packetId, CancellationToken ct)
    {
        var record = await _store.GetPacketAsync(packetId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        var dissection = record.Buffer is null ? null : _pipeline.Run(record.Buffer, record.Id);
        return new PacketInspection(record, dissection);
    }
}
