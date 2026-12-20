namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>解析器契约：每个解析器只做单层解析，sealed 实现、可独立注册/禁用。</summary>
public interface IDissector
{
    /// <summary>本解析器负责的协议。</summary>
    ProtocolId Protocol { get; }

    /// <summary>解析器元数据。</summary>
    DissectorMetadata Metadata { get; }

    /// <summary>是否可以解析当前切片（通常由上层 NextProtocol 决定，端口/魔数启发式在此判断）。</summary>
    bool CanDissect(in DissectionContext context);

    /// <summary>解析当前层；不得修改包字节，不得抛出预期内异常。</summary>
    DissectionResult Dissect(in DissectionContext context);
}
