namespace NetLens.Kernel.Models;

/// <summary>一次发布（归一化后的 Release；主文档 §3.8.1）。</summary>
/// <param name="Tag">标签（如 <c>v1.2.3</c>）。</param>
/// <param name="Version">解析后的版本。</param>
/// <param name="Channel">发布渠道。</param>
/// <param name="IsPrerelease">是否为预发布。</param>
/// <param name="Title">标题。</param>
/// <param name="NotesMarkdown">发布说明（Markdown）。</param>
/// <param name="PublishedAt">发布时间。</param>
/// <param name="HtmlUrl">发布页面地址。</param>
/// <param name="Assets">资产列表。</param>
/// <param name="Manifest">已验签的更新清单（可空）。</param>
public sealed record ReleaseInfo(
    string Tag,
    SemanticVersion Version,
    ReleaseChannel Channel,
    bool IsPrerelease,
    string Title,
    string NotesMarkdown,
    DateTimeOffset PublishedAt,
    string HtmlUrl,
    IReadOnlyList<UpdateAsset> Assets,
    UpdateManifest? Manifest = null)
{
    /// <summary>判断当前版本是否比给定版本更新。</summary>
    /// <param name="version">当前版本。</param>
    public bool IsNewerThan(SemanticVersion version) => Version.CompareTo(version) > 0;
}
