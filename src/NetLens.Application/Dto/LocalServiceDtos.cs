namespace NetLens.Application.Dto;

/// <summary>本地服务状态（API / MCP / 代理）。</summary>
/// <param name="Service">服务名：<c>api</c> / <c>mcp</c> / <c>proxy</c>。</param>
/// <param name="Running">是否运行中。</param>
/// <param name="Port">当前监听端口（未运行时为配置默认端口或 0）。</param>
/// <param name="Detail">补充说明（中文，如监听地址 / 警告）。</param>
public sealed record LocalServiceStatusDto(string Service, bool Running, int Port, string Detail);
