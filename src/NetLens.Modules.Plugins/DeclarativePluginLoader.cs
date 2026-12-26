namespace NetLens.Modules.Plugins;

using System.Text.Json;
using NetLens.Kernel.Contracts;

/// <summary>
/// 声明式插件加载器（§14.2）：读取插件目录下的纯数据文件并登记为扩展点——
/// <c>knowledge.json</c>（知识包）、<c>analysis-rules.json</c>（包头谓词分析规则）、
/// <c>filter-fields.json</c>（派生查询字段）、<c>format-spec.json</c>（固定布局格式）、
/// <c>ui-panels.json</c>（声明式面板）。只解析 JSON，不执行代码。
/// </summary>
public sealed class DeclarativePluginLoader(string pluginDirectory, int maxFileBytes = 512 * 1024, int maxEntriesPerFile = 500)
{
    private static readonly (string File, string ExtensionPoint)[] Files =
    [
        ("knowledge.json", "knowledge-pack"),
        ("analysis-rules.json", "packet-analyzer"),
        ("filter-fields.json", "filter-field"),
        ("format-spec.json", "packet-format"),
        ("ui-panels.json", "ui-panel"),
    ];

    /// <summary>插件目录。</summary>
    public string PluginDirectory => pluginDirectory;

    /// <summary>加载全部声明式文件并登记扩展点；返回登记数量。解析失败抛含 <c>PLG-2001</c> 的异常。</summary>
    public async ValueTask<int> LoadAsync(PluginRegistration registration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        var registered = 0;
        foreach (var (file, extensionPoint) in Files)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(pluginDirectory, file);
            if (!File.Exists(path))
            {
                continue;
            }

            var length = new FileInfo(path).Length;
            if (length > maxFileBytes)
            {
                throw new InvalidOperationException($"PLG-2001 声明式文件过大：{file}（上限 {maxFileBytes} 字节）");
            }

            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(bytes);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"PLG-2001 声明式文件 JSON 无效：{file}：{ex.Message}");
            }

            using (document)
            {
                foreach (var key in ExtractKeys(document.RootElement, file))
                {
                    registration.Add(extensionPoint, key);
                    registered++;
                }
            }
        }

        return registered;
    }

    private IEnumerable<string> ExtractKeys(JsonElement root, string file)
    {
        var array = FindArray(root);
        if (array is { } items)
        {
            if (items.GetArrayLength() > maxEntriesPerFile)
            {
                throw new InvalidOperationException($"PLG-2001 声明式条目过多：{file}（上限 {maxEntriesPerFile} 项）");
            }

            var index = 0;
            foreach (var item in items.EnumerateArray())
            {
                var id = item.ValueKind is JsonValueKind.Object
                    && item.TryGetProperty("id", out var idElement)
                    && idElement.ValueKind is JsonValueKind.String
                    ? idElement.GetString()
                    : null;
                yield return string.IsNullOrWhiteSpace(id) ? $"{file}#{index}" : id!;
                index++;
            }

            yield break;
        }

        if (root.ValueKind is JsonValueKind.Object
            && root.TryGetProperty("id", out var rootId)
            && rootId.ValueKind is JsonValueKind.String
            && !string.IsNullOrWhiteSpace(rootId.GetString()))
        {
            yield return rootId.GetString()!;
            yield break;
        }

        yield return Path.GetFileNameWithoutExtension(file);
    }

    private static JsonElement? FindArray(JsonElement root)
    {
        if (root.ValueKind is JsonValueKind.Array)
        {
            return root;
        }

        if (root.ValueKind is not JsonValueKind.Object)
        {
            return null;
        }

        foreach (var name in new[] { "entries", "items", "rules", "fields", "formats", "panels" })
        {
            if (root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Array)
            {
                return value;
            }
        }

        return null;
    }
}
