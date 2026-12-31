namespace NetLens.UI.Services;

using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Modification;
using NetLens.Services.Query;
using NetLens.Services.Recapture;
using NetLens.Services.Replay;

/// <summary>改包源包（原帧字节 + 元信息）。</summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Sequence">会话内序号。</param>
/// <param name="TotalBytes">原帧总字节数。</param>
/// <param name="Bytes">原帧字节（超长时按 <see cref="PacketModifyService.MaxSourceBytes"/> 截断）。</param>
/// <param name="Truncated">是否被截断。</param>
public sealed record PacketModifySource(long PacketId, long Sequence, int TotalBytes, byte[] Bytes, bool Truncated);

/// <summary>回抓验证结果。</summary>
/// <param name="Hits">命中的回抓包 ID 列表。</param>
/// <param name="Stage">轨迹当前阶段。</param>
/// <param name="LinkCount">轨迹上的回抓边数量。</param>
/// <param name="ActiveWatches">剩余活跃回抓期望数。</param>
/// <param name="Note">未命中时的补充说明（如会话模式导致无法回抓；可空）。</param>
public sealed record RecaptureVerifyResult(IReadOnlyList<long> Hits, ModificationStage Stage, int LinkCount, int ActiveWatches, string? Note = null);

/// <summary>
/// 改包 / 封包 / 回抓验证的界面领域服务（F129 部分）：把 <see cref="ModificationService"/>（规划 → 校验 → 按通道执行 → 回抓期望）、
/// <see cref="GetPacketHexUseCase"/>（读原帧）与 <see cref="ComposerService"/>（TCP/UDP 载荷发送）收敛成界面可直接调用的最小面。
/// 不含任何界面控件逻辑，可 headless 单测。
/// </summary>
public sealed class PacketModifyService
{
    /// <summary>读取原帧字节的最大长度（覆盖常见 64KB 帧）。</summary>
    public const int MaxSourceBytes = 65535;

    private readonly ModificationService _modifications;
    private readonly GetPacketHexUseCase _hex;
    private readonly ComposerService _composer;
    private readonly TrafficQueryService _query;
    private readonly RecaptureCorrelationService _correlator;
    private readonly ILineageStore _lineage;
    private readonly ISessionStore _sessions;

    /// <summary>构造改包界面服务。</summary>
    public PacketModifyService(
        ModificationService modifications,
        GetPacketHexUseCase hex,
        ComposerService composer,
        TrafficQueryService query,
        RecaptureCorrelationService correlator,
        ILineageStore lineage,
        ISessionStore sessions)
    {
        ArgumentNullException.ThrowIfNull(modifications);
        ArgumentNullException.ThrowIfNull(hex);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(correlator);
        ArgumentNullException.ThrowIfNull(lineage);
        ArgumentNullException.ThrowIfNull(sessions);
        _modifications = modifications;
        _hex = hex;
        _composer = composer;
        _query = query;
        _correlator = correlator;
        _lineage = lineage;
        _sessions = sessions;
    }

    /// <summary>查询会话模式（改包对话框在「封包发送」回执里据此提前说明回抓验证是否适用）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<CaptureMode?> GetSessionModeAsync(long sessionId, CancellationToken ct = default)
    {
        var session = await _sessions.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        return session?.Mode;
    }

    /// <summary>读取源包原帧字节（十六进制字符串 → 字节数组）。</summary>
    public async Task<Result<PacketModifySource>> LoadSourceAsync(long packetId, CancellationToken ct = default)
    {
        var result = await _hex.ExecuteAsync(packetId, MaxSourceBytes, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return Result<PacketModifySource>.Failure(result.Error ?? new ErrorInfo(ErrorKind.NotFound, "ui.modify.source_missing", "无法读取源包字节。"));
        }

        var dto = result.Value;
        if (dto.Unavailable)
        {
            return Result<PacketModifySource>.Failure(new ErrorInfo(ErrorKind.Unsupported, "ui.modify.source_unavailable", dto.SourceNote ?? "源包字节不可用。"));
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromHexString(CompactHex(dto.Hex));
        }
        catch (FormatException)
        {
            return Result<PacketModifySource>.Failure(new ErrorInfo(ErrorKind.Internal, "ui.modify.source_corrupt", "源包字节不是合法十六进制。"));
        }

        return Result<PacketModifySource>.Success(new PacketModifySource(dto.PacketId, dto.Sequence, dto.TotalBytes, bytes, dto.Truncated));
    }

    /// <summary>规划改包草案（落轨迹）。</summary>
    public Task<ModificationPlan> PlanAsync(ModificationPlanRequest request, CancellationToken ct = default) =>
        _modifications.PlanAsync(request, ct);

    /// <summary>校验计划并产出干跑预览（修改后帧字节 / 字段变化 / 问题 / 已应用修复器）。</summary>
    public Task<ModificationValidation> ValidateAsync(ModificationPlan plan, CancellationToken ct = default) =>
        _modifications.ValidateAsync(plan, ct);

    /// <summary>按通道执行（干跑或真实提交/发送；成功后按选项登记回抓期望）。</summary>
    public Task<ModificationExecutionResult> ExecuteAsync(ModificationPlan plan, ModificationExecutionOptions options, CancellationToken ct = default) =>
        _modifications.ExecuteAsync(plan, options, ct);

    /// <summary>用发送器（UDP / TCP）把改后字节作为载荷发往目标主机端口。</summary>
    public Task<Result<SendResult>> SendPayloadAsync(SendTransport transport, string host, int port, string payloadHex, CancellationToken ct = default) =>
        _composer.SendAsync(new ComposerSendRequest(transport, host, port, payloadHex), ct);

    /// <summary>
    /// 回抓验证：清扫过期期望，在会话里扫描 <paramref name="since"/> 之后到达的包并逐个尝试与活跃回抓期望关联，
    /// 最后返回轨迹阶段与命中包。用于「封包 → 抓包回显 → 关联」闭环。
    /// </summary>
    /// <param name="lineageId">改包轨迹 ID。</param>
    /// <param name="sessionId">抓包会话 ID。</param>
    /// <param name="since">只关联该时间之后到达的包（通常为封包时刻）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<RecaptureVerifyResult> VerifyRecaptureAsync(Guid lineageId, long sessionId, DateTimeOffset since, CancellationToken ct = default)
    {
        await _correlator.SweepExpiredAsync(ct).ConfigureAwait(false);
        var session = await _sessions.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        if (session is null)
        {
            var missing = await _lineage.GetAsync(lineageId, ct).ConfigureAwait(false);
            return new RecaptureVerifyResult(
                [],
                missing?.State ?? ModificationStage.Sent,
                missing?.Links.Count ?? 0,
                _correlator.ActiveWatches.Count,
                "会话不存在，无法回抓验证。");
        }

        var hits = new List<long>();
        long? cursor = null;
        const int PageSize = 2000;
        // 回抓包一定在会话尾部：从序号游标逐页扫到末尾，只对 since 之后落库的包做关联（大页减少往返）。
        while (true)
        {
            var count = 0;
            long? last = null;
            await foreach (var record in _query.QueryPacketsAsync(new PacketQuery(sessionId, cursor, PageSize), ct).ConfigureAwait(false))
            {
                count++;
                last = record.Sequence;
                if (record.Timestamp < since)
                {
                    continue;
                }

                var link = await _correlator.TryCorrelateAsync(record.Id, ct).ConfigureAwait(false);
                if (link is not null)
                {
                    hits.Add(record.Id);
                }
            }

            if (count < PageSize || last is null || last == cursor)
            {
                break;
            }

            cursor = last;
        }

        var lineage = await _lineage.GetAsync(lineageId, ct).ConfigureAwait(false);
        string? note = null;
        if (hits.Count == 0)
        {
            note = session.Mode switch
            {
                CaptureMode.Application => "应用定向抓包会话只收录目标应用的包；改包引擎从分析器进程发出的回显包不属于目标应用，不会被该会话收录。回抓验证请在网卡通道（Wi-Fi 等）会话中进行；应用通道可用「发送改后字节」配合本地监听确认送达。",
                CaptureMode.FileImport => "静态导入会话不会再有新包，无法回抓验证；请在实时抓包（网卡 / Web 代理）会话里做改包封包回抓。",
                CaptureMode.Proxy => "Web 代理会话只收录经代理转发的明文流量；改包引擎从分析器进程发出的回显包不经过代理，不会被该会话收录。回抓验证请在网卡通道会话中进行，或用「发送改后字节」配合本地监听确认送达。",
                _ => null,
            };
        }

        return new RecaptureVerifyResult(
            hits,
            lineage?.State ?? ModificationStage.Sent,
            lineage?.Links.Count ?? 0,
            _correlator.ActiveWatches.Count,
            note);
    }

    /// <summary>去除十六进制文本中的空白与分隔符（兼容空格 / 冒号 / 短横线 / 换行）。</summary>
    public static string CompactHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
        {
            return string.Empty;
        }

        var chars = new List<char>(hex.Length);
        foreach (var ch in hex)
        {
            if (Uri.IsHexDigit(ch))
            {
                chars.Add(ch);
            }
        }

        return new string([.. chars]);
    }

    /// <summary>解析偏移文本：支持十进制与 <c>0x</c> 十六进制前缀。</summary>
    public static bool TryParseOffset(string? text, out int value)
    {
        value = 0;
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(trimmed[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;
        }

        return int.TryParse(trimmed, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}
