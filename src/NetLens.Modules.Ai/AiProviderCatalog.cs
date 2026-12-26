namespace NetLens.Modules.Ai;

/// <summary>内置 AI Provider 预设（M13）：只描述默认地址与模型，用户可在 Provider 设置里覆盖。</summary>
/// <param name="Id">稳定标识（不区分大小写）。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="BaseUrl">OpenAI 兼容接口根地址（如 <c>https://api.openai.com/v1</c>）。</param>
/// <param name="DefaultModel">默认模型标识。</param>
/// <param name="RequiresApiKey">是否通常需要 API Key（仅提示，不强制）。</param>
/// <param name="Description">说明。</param>
public sealed record AiProviderDefinition(
    string Id,
    string DisplayName,
    string BaseUrl,
    string DefaultModel,
    bool RequiresApiKey,
    string Description);

/// <summary>内置 Provider 目录（M13）：OpenAI 兼容、DeepSeek、本地 Ollama 与自定义端点。</summary>
public static class AiProviderCatalog
{
    private static readonly AiProviderDefinition[] Items =
    [
        new(
            "openai",
            "OpenAI 兼容",
            "https://api.openai.com/v1",
            "gpt-4o-mini",
            RequiresApiKey: true,
            "OpenAI Chat Completions 兼容接口；可改为代理或自建网关地址。"),
        new(
            "deepseek",
            "DeepSeek",
            "https://api.deepseek.com/v1",
            "deepseek-chat",
            RequiresApiKey: true,
            "DeepSeek 开放平台（OpenAI 兼容）。"),
        new(
            "ollama",
            "本地 Ollama",
            "http://127.0.0.1:11434/v1",
            "qwen2.5:7b",
            RequiresApiKey: false,
            "本机 Ollama 的 OpenAI 兼容端点，不离开本机。"),
        new(
            "custom",
            "自定义（OpenAI 兼容）",
            "http://127.0.0.1:8000/v1",
            "local-model",
            RequiresApiKey: false,
            "任意 OpenAI Chat Completions 兼容端点。"),
    ];

    /// <summary>全部内置 Provider（按登记顺序）。</summary>
    public static IReadOnlyList<AiProviderDefinition> All => Items;

    /// <summary>按标识取内置 Provider（不区分大小写）。</summary>
    /// <param name="id">Provider 标识。</param>
    /// <param name="definition">取到的定义。</param>
    public static bool TryGet(string? id, out AiProviderDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var trimmed = id.Trim();
            foreach (var item in Items)
            {
                if (string.Equals(item.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = item;
                    return true;
                }
            }
        }

        definition = Items[0];
        return false;
    }
}
