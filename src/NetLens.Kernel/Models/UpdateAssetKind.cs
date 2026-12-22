namespace NetLens.Kernel.Models;

/// <summary>发布资产种类（主文档 §19 辅助记录）。</summary>
public enum UpdateAssetKind
{
    /// <summary>更新清单。</summary>
    Manifest,

    /// <summary>清单签名。</summary>
    ManifestSignature,

    /// <summary>完整包。</summary>
    Package,

    /// <summary>增量补丁。</summary>
    Delta,

    /// <summary>发布说明。</summary>
    Notes,
}
