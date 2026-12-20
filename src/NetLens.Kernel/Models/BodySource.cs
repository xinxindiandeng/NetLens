namespace NetLens.Kernel.Models;

/// <summary>消息体来源。</summary>
public enum BodySource
{
    /// <summary>抓包得到。</summary>
    Captured,

    /// <summary>改包修改。</summary>
    Modified,

    /// <summary>Mock 生成。</summary>
    Mocked,

    /// <summary>重组/重建。</summary>
    Reconstructed,
}
