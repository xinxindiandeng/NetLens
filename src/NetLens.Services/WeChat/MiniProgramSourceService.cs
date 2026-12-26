namespace NetLens.Services.WeChat;

using NetLens.Modules.WeChat;

/// <summary>本机小程序包候选（F318）：只读扫描结果，路径为原文件引用，不复制、不改微信目录。</summary>
/// <param name="Path">包文件绝对路径。</param>
/// <param name="AppId">路径中推断出的 appid（没有为空）。</param>
/// <param name="Version">appid 之后的纯数字目录（没有为空）。</param>
/// <param name="SizeBytes">字节数。</param>
/// <param name="ModifiedAt">最后修改时间（UTC）。</param>
/// <param name="Format">文件头探测出的格式名称。</param>
public sealed record MiniProgramDiscoveredSource(
    string Path,
    string? AppId,
    int? Version,
    long SizeBytes,
    DateTimeOffset ModifiedAt,
    string Format);

/// <summary>本机小程序包来源发现（F318）：薄包装模块实现，向应用层与界面屏蔽模块类型。</summary>
public sealed class MiniProgramSourceService
{
    private readonly IReadOnlyList<string> _defaultRoots;

    /// <summary>构造服务：默认根目录取常见位置（我的文档下微信 Applet 目录，构造时计算一次）。</summary>
    public MiniProgramSourceService()
        : this(MiniProgramSourceDiscovery.DefaultRoots())
    {
    }

    /// <summary>构造服务并指定默认根目录（自定义位置或测试用）。</summary>
    /// <param name="defaultRoots">默认扫描根目录。</param>
    public MiniProgramSourceService(IReadOnlyList<string> defaultRoots)
    {
        ArgumentNullException.ThrowIfNull(defaultRoots);
        _defaultRoots = defaultRoots;
    }

    /// <summary>扫描候选包（按修改时间倒序、最多 <paramref name="maxFiles"/> 个）。</summary>
    /// <param name="roots">扫描根目录；空集合或 <c>null</c> 时用默认根目录。</param>
    /// <param name="maxFiles">最多返回数量。</param>
    /// <param name="ct">取消令牌。</param>
    public IReadOnlyList<MiniProgramDiscoveredSource> Discover(IReadOnlyList<string>? roots, int maxFiles = 200, CancellationToken ct = default)
    {
        var effective = roots is { Count: > 0 } ? roots : _defaultRoots;
        return
        [
            .. MiniProgramSourceDiscovery.Discover(effective, maxFiles, ct)
                .Select(source => new MiniProgramDiscoveredSource(
                    source.Path,
                    source.AppId,
                    source.Version,
                    source.SizeBytes,
                    source.ModifiedAt,
                    source.Format.ToString())),
        ];
    }
}
