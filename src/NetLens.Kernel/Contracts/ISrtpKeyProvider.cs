namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>SRTP/SRTCP 密钥来源（NSS Key Log 文件 / 手工导入 / 实验性 SDP-MITM 扩展点；主文档 §3.6.4）。</summary>
public interface ISrtpKeyProvider
{
    /// <summary>当前生效的密钥来源。</summary>
    WebRtcKeySource ActiveSource { get; }

    /// <summary>是否存在该 SSRC 的密钥。</summary>
    /// <param name="ssrc">同步源标识。</param>
    bool HasKeyFor(uint ssrc);

    /// <summary>从 NSS Key Log 流加载密钥，返回加载条数。</summary>
    /// <param name="keylog">密钥日志流。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<int> LoadNssKeyLogAsync(Stream keylog, CancellationToken ct);

    /// <summary>从 NSS Key Log 文件加载密钥，返回加载条数。</summary>
    /// <param name="path">文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<int> LoadNssKeyLogFileAsync(string path, CancellationToken ct);

    /// <summary>添加手工导入的密钥材料。</summary>
    /// <param name="material">密钥材料（仅内存）。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask AddManualAsync(SrtpKeyMaterial material, CancellationToken ct);

    /// <summary>尝试获取该 SSRC 的派生会话密钥。</summary>
    /// <param name="ssrc">同步源标识。</param>
    /// <param name="keys">派生密钥。</param>
    bool TryGetKeys(uint ssrc, out SrtpSessionKeys keys);

    /// <summary>清空全部密钥。</summary>
    void Clear();
}
