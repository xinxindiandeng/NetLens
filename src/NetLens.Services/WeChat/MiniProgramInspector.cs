namespace NetLens.Services.WeChat;

using System.Text.Json;
using System.Text.RegularExpressions;
using NetLens.Kernel.WeChat;

/// <summary>分包（<c>app.json</c> 的 <c>subPackages</c> 项）。</summary>
/// <param name="Root">分包根目录。</param>
/// <param name="Pages">分包内页面路径（已拼接 root）。</param>
public sealed record MiniProgramSubPackage(string Root, IReadOnlyList<string> Pages);

/// <summary>小程序清单（F323）：来自 <c>manifest.json</c> + <c>app.json</c>。</summary>
/// <param name="PackageId">包标识。</param>
/// <param name="AppId">appid（可空）。</param>
/// <param name="Decrypted">是否经过解密。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="TotalBytes">总字节数。</param>
/// <param name="Pages">主包页面路径（按 <c>app.json</c> 顺序）。</param>
/// <param name="SubPackages">分包。</param>
/// <param name="KindCounts">按文件类型的计数。</param>
public sealed record MiniProgramInventory(
    string PackageId,
    string? AppId,
    bool Decrypted,
    int FileCount,
    long TotalBytes,
    IReadOnlyList<string> Pages,
    IReadOnlyList<MiniProgramSubPackage> SubPackages,
    IReadOnlyDictionary<MiniProgramFileKind, int> KindCounts);

/// <summary>静态风险等级（只做提示，不是结论）。</summary>
public enum MiniProgramRiskLevel
{
    /// <summary>提示。</summary>
    Info,

    /// <summary>低。</summary>
    Low,

    /// <summary>中。</summary>
    Medium,

    /// <summary>高。</summary>
    High,
}

/// <summary>静态风险条目（命中规则 + 文件 + 证据片段）。</summary>
/// <param name="RuleId">规则标识（稳定，可作过滤键）。</param>
/// <param name="Level">等级。</param>
/// <param name="File">命中文件（包内相对路径）。</param>
/// <param name="Summary">说明。</param>
/// <param name="Evidence">证据片段（已截断；仅本地展示）。</param>
public sealed record MiniProgramRisk(
    string RuleId,
    MiniProgramRiskLevel Level,
    string File,
    string Summary,
    string? Evidence = null);

/// <summary>
/// 小程序包检查器：清单聚合（F323）与静态风险扫描（F324）。
/// 只读取已解包产物（经 <see cref="MiniProgramPackageService.ReadFileAsync"/>，受上限与路径守卫约束），不执行、不改写任何内容。
/// </summary>
public sealed class MiniProgramInspector(MiniProgramPackageService packages, int maxScanFiles = 200, int maxScanBytesPerFile = 256 * 1024)
{
    private const int AppJsonMaxBytes = 512 * 1024;
    private const int EvidenceMaxLength = 120;
    private const int MaxMatchesPerRulePerFile = 3;

    private static readonly MiniProgramRiskRule[] Rules =
    [
        new("wx.risk.plain-http", MiniProgramRiskLevel.Medium, "明文 HTTP 地址（可被中间人读取或篡改）",
            new Regex(@"http://[A-Za-z0-9_.\-]+(?::\d+)?", RegexOptions.CultureInvariant)),
        new("wx.risk.sensitive-api", MiniProgramRiskLevel.Medium, "敏感能力调用（需确认授权与用途）",
            new Regex(@"\bwx\.(?:getUserInfo|getUserProfile|getLocation|chooseAddress|openDocument|getWeRunData)\s*\(",
                RegexOptions.CultureInvariant)),
        new("wx.risk.hardcoded-secret", MiniProgramRiskLevel.High, "疑似硬编码密钥或口令",
            new Regex(@"(?i)(?:app_?secret|secret_?key|access_?key|password|passwd)\s*[:=]\s*[""'][^""']{6,}",
                RegexOptions.CultureInvariant)),
        new("wx.risk.dynamic-exec", MiniProgramRiskLevel.Medium, "动态执行字符串代码",
            new Regex(@"\beval\s*\(|new\s+Function\s*\(", RegexOptions.CultureInvariant)),
    ];

    /// <summary>聚合清单：appid / 页面 / 分包 / 文件类型计数。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramInventory> BuildInventoryAsync(string packageId, CancellationToken ct)
    {
        var manifest = await packages.GetManifestAsync(packageId, ct).ConfigureAwait(false);
        var pages = new List<string>();
        var subPackages = new List<MiniProgramSubPackage>();
        var appJson = manifest.Files.Find(file => file.Path is "app.json" or "app-config.json");
        if (appJson is not null)
        {
            var content = await packages.ReadFileAsync(packageId, appJson.Path, AppJsonMaxBytes, ct).ConfigureAwait(false);
            if (content.IsText)
            {
                ParseAppJson(content.Text, pages, subPackages);
            }
        }

        var kindCounts = manifest.Files
            .GroupBy(file => MiniProgramFileKinds.Classify(file.Path))
            .ToDictionary(group => group.Key, group => group.Count());
        return new MiniProgramInventory(
            manifest.PackageId,
            manifest.AppId,
            manifest.Decrypted,
            manifest.FileCount,
            manifest.TotalBytes,
            pages,
            subPackages,
            kindCounts);
    }

    /// <summary>静态风险扫描：只读文本类文件（js/wxs/json/wxml），受文件数与单文件上限约束。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<MiniProgramRisk>> ScanRisksAsync(string packageId, CancellationToken ct)
    {
        var manifest = await packages.GetManifestAsync(packageId, ct).ConfigureAwait(false);
        var risks = new List<MiniProgramRisk>();
        var scanned = 0;
        foreach (var file in manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (scanned >= maxScanFiles)
            {
                break;
            }

            if (MiniProgramFileKinds.Classify(file.Path)
                is not (MiniProgramFileKind.JavaScript or MiniProgramFileKind.Wxs or MiniProgramFileKind.Json or MiniProgramFileKind.Wxml))
            {
                continue;
            }

            if (file.Size > maxScanBytesPerFile)
            {
                continue;
            }

            var content = await packages.ReadFileAsync(packageId, file.Path, maxScanBytesPerFile, ct).ConfigureAwait(false);
            if (!content.IsText)
            {
                continue;
            }

            scanned++;
            foreach (var rule in Rules)
            {
                var matches = rule.Pattern.Matches(content.Text);
                foreach (Match match in matches.Take(MaxMatchesPerRulePerFile))
                {
                    risks.Add(new MiniProgramRisk(rule.RuleId, rule.Level, file.Path, rule.Summary, Excerpt(match.Value)));
                }
            }
        }

        return risks;
    }

    private static void ParseAppJson(string text, List<string> pages, List<MiniProgramSubPackage> subPackages)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            // ponytail: 小程序的 app.json 常带注释或非严格 JSON；解析失败就只退回「清单无页面信息」，不做容错解析器。
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (root.TryGetProperty("pages", out var pageArray) && pageArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pageArray.EnumerateArray())
                {
                    if (page.ValueKind == JsonValueKind.String && page.GetString() is { Length: > 0 } value)
                    {
                        pages.Add(value);
                    }
                }
            }

            foreach (var name in (string[])["subPackages", "subpackages"])
            {
                if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("root", out var rootValue)
                        || rootValue.GetString() is not { Length: > 0 } subRoot)
                    {
                        continue;
                    }

                    var subPages = new List<string>();
                    if (item.TryGetProperty("pages", out var subPageArray) && subPageArray.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var page in subPageArray.EnumerateArray())
                        {
                            if (page.GetString() is { Length: > 0 } value)
                            {
                                subPages.Add(value);
                            }
                        }
                    }

                    subPackages.Add(new MiniProgramSubPackage(subRoot, subPages));
                }
            }
        }
    }

    private static string Excerpt(string value) =>
        value.Length <= EvidenceMaxLength ? value : value[..EvidenceMaxLength] + "…";

    private sealed record MiniProgramRiskRule(string RuleId, MiniProgramRiskLevel Level, string Summary, Regex Pattern);
}
