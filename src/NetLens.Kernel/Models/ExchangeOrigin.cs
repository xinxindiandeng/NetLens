namespace NetLens.Kernel.Models;

/// <summary>应用层会话来源。</summary>
public enum ExchangeOrigin
{
    /// <summary>MITM 代理观测。</summary>
    Proxy,

    /// <summary>原始包重组得到。</summary>
    RawReassembled,

    /// <summary>重放产生。</summary>
    Replay,

    /// <summary>导入文件。</summary>
    Imported,
}
