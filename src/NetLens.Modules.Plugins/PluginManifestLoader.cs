namespace NetLens.Modules.Plugins;

using System.Text.Json;
using NetLens.Kernel.Contracts;

/// <summary>
/// 解析并校验 <c>plugins/&lt;id&gt;/plugin.json</c>（§14.2 清单最小面 + 权限 / 配额）。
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

        var permissions = ParsePermissions(dto.Permissions, out error);
        if (permissions is null)
        {
            return null;
        }

        var quota = ParseQuota(dto.Quota, out error);
        if (quota is null)
        {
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
            dto.Description,
            permissions,
            quota);

        return Validate(manifest, out error) ? manifest : null;
    }

    private static PluginPermissions? ParsePermissions(Dictionary<string, JsonElement>? raw, out string? error)
    {
        error = null;
        if (raw is null || raw.Count == 0)
        {
            return PluginPermissions.None;
        }

        var enabled = new List<string>();
        foreach (var (name, value) in raw)
        {
            if (!PluginPermissions.KnownNames.Contains(name))
            {
                error = $"PLG-2001 未知权限名：{name}";
                return null;
            }

            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                error = $"PLG-2001 权限位必须为布尔值：{name}";
                return null;
            }

            if (value.GetBoolean())
            {
                enabled.Add(name);
            }
        }

        return PluginPermissions.FromNames(enabled, out error);
    }

    private static PluginQuota? ParseQuota(QuotaDto? dto, out string? error)
    {
        error = null;
        if (dto is null)
        {
            return PluginQuota.Default;
        }

        var quota = new PluginQuota(
            dto.MaxMemoryBytes ?? PluginQuota.Default.MaxMemoryBytes,
            dto.MaxCpuMsPerPacket ?? PluginQuota.Default.MaxCpuMsPerPacket,
            dto.MaxPacketsPerSecond ?? PluginQuota.Default.MaxPacketsPerSecond,
            dto.MaxKvBytes ?? PluginQuota.Default.MaxKvBytes,
            dto.MaxKvEntries ?? PluginQuota.Default.MaxKvEntries,
            dto.MaxNoteBytes ?? PluginQuota.Default.MaxNoteBytes,
            dto.MaxAsyncConcurrency ?? PluginQuota.Default.MaxAsyncConcurrency);

        if (quota.MaxMemoryBytes is <= 0 or > 4L * 1024 * 1024 * 1024
            || quota.MaxCpuMsPerPacket is < 0 or > 10_000
            || quota.MaxPacketsPerSecond is <= 0 or > 1_000_000
            || quota.MaxKvBytes is <= 0 or > 1024L * 1024 * 1024
            || quota.MaxKvEntries is <= 0 or > 1_000_000
            || quota.MaxNoteBytes is <= 0 or > 1024 * 1024
            || quota.MaxAsyncConcurrency is < 1 or > 64)
        {
            error = "PLG-2001 配额无效（超出允许范围）";
            return null;
        }

        return quota;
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
        string? Description,
        Dictionary<string, JsonElement>? Permissions,
        QuotaDto? Quota);

    private sealed record QuotaDto(
        long? MaxMemoryBytes,
        int? MaxCpuMsPerPacket,
        int? MaxPacketsPerSecond,
        long? MaxKvBytes,
        int? MaxKvEntries,
        int? MaxNoteBytes,
        int? MaxAsyncConcurrency);
}
