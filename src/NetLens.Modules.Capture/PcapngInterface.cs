namespace NetLens.Modules.Capture;

/// <summary>pcapng 接口描述（链路类型、快照长度、时间戳分辨率）。</summary>
internal sealed record PcapngInterface(int LinkType, int SnapLen, int TsResol = 6, bool TsResolPowerOfTwo = false);
