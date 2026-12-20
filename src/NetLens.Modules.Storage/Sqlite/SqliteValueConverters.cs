namespace NetLens.Modules.Storage.Sqlite;

using System.Text.Json;
using NetLens.Kernel.Models;

/// <summary>SQLite 行值转换：时间纳秒、专家 JSON 与流键列映射。</summary>
internal static class SqliteValueConverters
{
    private const long NanosPerTick = 100;

    /// <summary>时间转 Unix 纳秒（UTC，100ns 精度）。</summary>
    public static long ToNanos(DateTimeOffset value) => (value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) * NanosPerTick;

    /// <summary>Unix 纳秒转 UTC 时间。</summary>
    public static DateTimeOffset FromNanos(long nanos) =>
        new(DateTimeOffset.UnixEpoch.UtcTicks + (nanos / NanosPerTick), TimeSpan.Zero);

    /// <summary>专家信息序列化为 JSON；空列表返回 <c>null</c>。</summary>
    public static string? SerializeExperts(IReadOnlyList<ExpertInfo> experts) =>
        experts.Count == 0 ? null : JsonSerializer.Serialize(experts);

    /// <summary>反序列化专家信息。</summary>
    public static IReadOnlyList<ExpertInfo> DeserializeExperts(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return Array.Empty<ExpertInfo>();
        }

        return JsonSerializer.Deserialize<List<ExpertInfo>>(json) ?? (IReadOnlyList<ExpertInfo>)Array.Empty<ExpertInfo>();
    }
}
