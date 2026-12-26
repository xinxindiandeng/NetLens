namespace NetLens.Services.Ai.Tools;

using NetLens.Kernel.Contracts;
using NetLens.Modules.Ai;
using NetLens.Services.Follow;
using NetLens.Services.Query;

/// <summary>内置只读 AI 工具目录（M13）：一次登记全部只读查询工具，不包含任何写操作。</summary>
public static class AiToolCatalog
{
    private static readonly string[] Names =
    [
        "get_session_overview",
        "search_packets",
        "get_packet_detail",
        "get_flow",
        "get_exchange",
        "follow_stream",
        "get_statistics",
        "generate_display_filter",
    ];

    /// <summary>内置只读工具名（稳定标识，按登记顺序）。</summary>
    public static IReadOnlyList<string> DefaultToolNames => Names;

    /// <summary>把全部内置只读工具登记到注册表，返回本次新登记数量（重复登记不覆盖）。</summary>
    /// <param name="registry">工具注册表。</param>
    /// <param name="query">流量查询服务（只读）。</param>
    /// <param name="follow">追踪流服务（只读）。</param>
    /// <param name="store">会话存储（只读）。</param>
    public static int RegisterDefaults(
        AiToolRegistry registry,
        TrafficQueryService query,
        FollowStreamService follow,
        ISessionStore store)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(store);

        IAiTool[] tools =
        [
            new GetSessionOverviewTool(query, store, follow),
            new SearchPacketsTool(query),
            new GetPacketDetailTool(query),
            new GetFlowTool(follow),
            new GetExchangeTool(query),
            new FollowStreamTool(follow),
            new GetStatisticsTool(query, store, follow),
            new GenerateDisplayFilterTool(),
        ];

        var registered = 0;
        foreach (var tool in tools)
        {
            if (registry.Register(tool))
            {
                registered++;
            }
        }

        return registered;
    }
}
