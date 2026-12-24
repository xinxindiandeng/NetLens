namespace NetLens.Modules.Plugins;

using System.Text.Json;
using NetLens.Kernel.Contracts;

/// <summary>
/// 解析并校验 <c>plugins/&lt;id&gt;/plugin.json</c>（§14.2 清单最小面）。
/// 只做数据结构校验，不加载程序集、不执行插件代码。
/// </summary>
public sealed class PluginManifestLoader(int maxManifestBytes = 256 * 1024)
{
    private const int MaxCapabilities = 32;
    private const int MaxRequiredModules = 16;

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>解析清单；失败返回 <c>null</c> 并给出中文错误（含 <c>PLG-2001</c> 前缀）。</summary>
    public IPluginManifest? Parse(ReadOnlySpan<byte> json, out string? error)
    {
        error = null;
        if (json.IsEmpty || json.Length > maxManifestBytes)
        {
            error = $"PLG-2001 清单大小无效（上限 {maxManifestBytes} 字节）";
            return null;
        }

        ManifestDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ManifestDto>(json, Options);
        }
        catch (JsonException ex)
        {
            error = $"PLG-2001 清单 JSON 无效：{ex.Message}";
            return null;
        }

        if (dto is null)
        {
            error = "PLG-2001 清单为空";
            return null;
        }

        if (!Enum.TryParse<PluginKind>(dto.Kind, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
        {
            error = $"PLG-2001 未知的插件形态：{dto.Kind}";
            return null;
        }

        var manifest = new IPluginManifest(
            dto.Id ?? string.Empty,
            dto.Name ?? string.Empty,
            dto.Version ?? string.Empty,
            dto.MinHostVersion ?? string.Empty,
            kind,
            dto.EntryAssembly,
            dto.Capabilities ?? [],
            dto.RequiredModules ?? [],
            dto.Author,
            dto.Description);

        return Validate(manifest, out error) ? manifest : null;
    }

    private static bool Validate(IPluginManifest manifest, out string? error)
    {
        error = null;
        if (!IsValidId(manifest.Id))
        {
            error = $"PLG-2001 插件 Id 非法（需小写字母/数字/点/连字符，1–128 字符）：{manifest.Id}";
            return false;
        }

        if (string.IsNullOrWhiteSpace(manifest.Name))
        {
            error = "PLG-2001 插件名称不能为空";
            return false;
        }

        if (!Version.TryParse(manifest.Version, out _))
        {
            error = $"PLG-2001 版本号无效：{manifest.Version}";
            return false;
        }

        if (!Version.TryParse(manifest.MinHostVersion, out _))
        {
            error = $"PLG-2001 最小宿主版本无效：{manifest.MinHostVersion}";
            return false;
        }

        if (manifest.Kind is PluginKind.DotNet && !IsSafeEntryAssembly(manifest.EntryAssembly))
        {
            error = "PLG-2001 DotNet 插件必须给出裸文件名形式的 entryAssembly（不得含路径分隔符或 ..）";
            return false;
        }

        if (manifest.Capabilities.Count > MaxCapabilities || manifest.Capabilities.Any(string.IsNullOrWhiteSpace))
        {
            error = $"PLG-2001 能力列表无效（上限 {MaxCapabilities} 项且不得为空项）";
            return false;
        }

        if (manifest.RequiredModules.Count > MaxRequiredModules)
        {
            error = $"PLG-2001 依赖模块过多（上限 {MaxRequiredModules} 项）";
            return false;
        }

        return true;
    }

    private static bool IsValidId(string id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 128
        && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-');

    private static bool IsSafeEntryAssembly(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && !name.Contains('/', StringComparison.Ordinal)
        && !name.Contains('\\', StringComparison.Ordinal)
        && !name.Contains("..", StringComparison.Ordinal);

    // ponytail: 反射 JSON 足够（清单极小、仅发现期执行一次），不进 AOT 热路径；AOT 时换源生成即可。
    private sealed record ManifestDto(
        string? Id,
        string? Name,
        string? Version,
        string? MinHostVersion,
        string? Kind,
        string? EntryAssembly,
        IReadOnlyList<string>? Capabilities,
        IReadOnlyList<string>? RequiredModules,
        string? Author,
        string? Description);
}
