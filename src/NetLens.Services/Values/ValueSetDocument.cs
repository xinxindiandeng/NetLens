namespace NetLens.Services.Values;

using System.Text.Json;

/// <summary>
/// 取值器方案文档（UI 规范 §26.4.8「导入 / 导出」）：分类清单 + 每个值的归属分类 + 值定义。
/// 导出带 <see cref="CurrentSchemaVersion"/>；导入时先校验版本再解析值，避免新旧结构混读。
/// </summary>
/// <param name="SchemaVersion">方案结构版本。</param>
/// <param name="Categories">分类清单（顺序即界面芯片顺序）。</param>
/// <param name="ItemCategories">值名称 → 分类（未分类的值不出现）。</param>
/// <param name="Items">值定义。</param>
public sealed record ValueSetDocument(
    int SchemaVersion,
    IReadOnlyList<string> Categories,
    IReadOnlyDictionary<string, string> ItemCategories,
    IReadOnlyList<ValueItem> Items)
{
    /// <summary>当前方案结构版本。</summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>序列化为方案 JSON。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>从方案 JSON 解析；版本不一致或结构非法抛中文 <see cref="FormatException"/>。</summary>
    /// <param name="json">方案 JSON 文本。</param>
    public static ValueSetDocument FromJson(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"方案不是有效 JSON：{ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("方案不是有效 JSON：根节点必须是对象。");
            }

            if (!root.TryGetProperty("schemaVersion", out var version) || version.ValueKind != JsonValueKind.Number)
            {
                throw new FormatException("方案缺少 schemaVersion，无法判断版本。");
            }

            var schema = version.GetInt32();
            if (schema != CurrentSchemaVersion)
            {
                throw new FormatException($"方案版本 {schema} 与当前支持的 {CurrentSchemaVersion} 不一致，无法导入。");
            }

            ValueSetDocument? parsed;
            try
            {
                parsed = root.Deserialize<ValueSetDocument>(Json);
            }
            catch (JsonException ex)
            {
                throw new FormatException($"方案结构非法：{ex.Message}");
            }

            if (parsed?.Items is not { } items)
            {
                throw new FormatException("方案缺少 items（值清单）。");
            }

            var blank = items.FirstOrDefault(item => string.IsNullOrWhiteSpace(item.Name));
            if (blank is not null)
            {
                throw new FormatException("方案里有值为空名称，无法导入。");
            }

            return parsed with { Items = items };
        }
    }
}
