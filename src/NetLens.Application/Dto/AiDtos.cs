namespace NetLens.Application.Dto;

/// <summary>AI Provider 配置 DTO（不含 API Key；Key 经独立命令写入凭据存储）。</summary>
/// <param name="Id">Provider 标识（内置目录之一：openai / deepseek / ollama / custom）。</param>
/// <param name="BaseUrl">OpenAI 兼容根地址（http / https）。</param>
/// <param name="Model">模型标识。</param>
/// <param name="Enabled">是否启用。</param>
public sealed record AiProviderDto(string Id, string BaseUrl, string Model, bool Enabled = true);
