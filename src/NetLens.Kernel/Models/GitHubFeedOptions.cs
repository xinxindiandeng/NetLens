namespace NetLens.Kernel.Models;

/// <summary>GitHub 版本源配置（构建期 <c>UpdateFeed.json</c> / 环境覆盖；主文档 §3.8.1）。</summary>
public sealed record GitHubFeedOptions
{
    /// <summary>仓库所属用户/组织。</summary>
    public string Owner { get; init; } = string.Empty;

    /// <summary>仓库名。</summary>
    public string Repo { get; init; } = string.Empty;

    /// <summary>GitHub API 基地址（默认 <c>https://api.github.com</c>）。</summary>
    public string ApiBaseUrl { get; init; } = "https://api.github.com";

    /// <summary>镜像基地址（可空）。</summary>
    public string? MirrorBaseUrl { get; init; }

    /// <summary>User-Agent（GitHub API 要求）。</summary>
    public string UserAgent { get; init; } = "NetLens";

    /// <summary>Token 凭据键名（可空；值只存 OS 凭据库）。</summary>
    public string? TokenSecretKey { get; init; }

    /// <summary>检查超时（默认 15 秒）。</summary>
    public TimeSpan CheckTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>下载超时（默认 10 分钟）。</summary>
    public TimeSpan DownloadTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>最大重试次数（默认 3）。</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>单包最大体积（MB，默认 2048）。</summary>
    public int MaxPackageMB { get; init; } = 2048;

    /// <summary>清单最大体积（KB，默认 256）。</summary>
    public int MaxManifestKB { get; init; } = 256;

    /// <summary>构造发布列表请求 URI。</summary>
    /// <param name="perPage">每页条数（默认 30）。</param>
    public Uri ReleasesUri(int perPage = 30) =>
        new(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{ApiBaseUrl.TrimEnd('/')}/repos/{Owner}/{Repo}/releases?per_page={perPage}"));

    /// <summary>解析资产下载地址（配置镜像时优先走镜像）。</summary>
    /// <param name="asset">发布资产。</param>
    public string AssetDownloadUrl(UpdateAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return string.IsNullOrWhiteSpace(MirrorBaseUrl)
            ? asset.DownloadUrl
            : $"{MirrorBaseUrl.TrimEnd('/')}/{asset.Name}";
    }
}
