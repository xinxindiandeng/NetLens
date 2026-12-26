namespace NetLens.Services.Ai.Tools;

using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>AI 工具入参 / 出参的 JSON 辅助（只读，不做任何写操作）。</summary>
internal static class AiToolJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>把结果对象序列化为 camelCase JSON（忽略空值）。</summary>
    public static JsonElement Serialize(object payload) =>
        JsonSerializer.SerializeToElement(payload, payload.GetType(), Options);

    /// <summary>读取必填正整数字段；缺失或非法抛 <c>ai.tool_invalid_arguments</c>。</summary>
    public static long RequireInt64(JsonElement arguments, string name)
    {
        if (TryGetValue(arguments, name, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0)
            {
                return number;
            }

            if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var parsed) && parsed > 0)
            {
                return parsed;
            }
        }

        throw Invalid(name, "必须是正整数。");
    }

    /// <summary>读取可选整数字段；缺失返回 <c>null</c>，类型非法抛 <c>ai.tool_invalid_arguments</c>。</summary>
    public static long? OptionalInt64(JsonElement arguments, string name)
    {
        if (!TryGetValue(arguments, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out var parsed))
        {
            return parsed;
        }

        throw Invalid(name, "必须是整数。");
    }

    /// <summary>读取可选字符串字段；缺失返回 <c>null</c>。</summary>
    public static string? OptionalString(JsonElement arguments, string name) =>
        TryGetValue(arguments, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>构造参数校验错误。</summary>
    public static NetLensException Invalid(string name, string reason) =>
        new(new ErrorInfo(ErrorKind.Validation, "ai.tool_invalid_arguments", $"工具参数 {name} {reason}"));

    private static bool TryGetValue(JsonElement arguments, string name, out JsonElement value)
    {
        if (arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out value)
            && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            return true;
        }

        value = default;
        return false;
    }
}
