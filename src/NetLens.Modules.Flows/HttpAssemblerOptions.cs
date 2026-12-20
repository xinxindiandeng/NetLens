namespace NetLens.Modules.Flows;

/// <summary>HTTP 会话拼装参数。</summary>
public sealed record HttpAssemblerOptions(
    int MaxHeaderBytes = 64 * 1024,
    int MaxBodyBytes = 64 * 1024 * 1024,
    bool PairByPipelining = true);
