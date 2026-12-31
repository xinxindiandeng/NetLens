namespace NetLens.Services.Binary;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Flows;
using NetLens.Services.Query;
using NetLens.Services.Toolbox;

/// <summary>字节格式化形式（选区复制 / 导出）。</summary>
public enum ByteSelectionFormat
{
    /// <summary>两位十六进制 + 空格（大写，与界面 Hex 列一致）。</summary>
    Hex,

    /// <summary>文本列（按指定编码；不可打印字符为 <c>·</c>）。</summary>
    Text,
}

/// <summary>字节窗口结果（只读快照）。</summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Sequence">会话内序号。</param>
/// <param name="Source">字节来源。</param>
/// <param name="Offset">窗口起点（相对来源起点）。</param>
/// <param name="MaxBytes">本次请求窗口上限。</param>
/// <param name="TotalBytes">该来源总字节数（不可用时为 0）。</param>
/// <param name="Bytes">窗口字节（不可用时为空数组）。</param>
/// <param name="Truncated">窗口之后是否还有剩余字节。</param>
/// <param name="Unavailable">来源当前不可用（此时不返回伪字节）。</param>
/// <param name="SourceNote">来源说明或不可用原因。</param>
/// <param name="Regions">窗口内的协议分区（偏移相对窗口起点）。</param>
/// <param name="FocusOffset">来源建议聚焦的来源内偏移（如重组流中本包贡献的起点；无建议时为 <c>null</c>）。</param>
public sealed record ByteWindow(
    long PacketId,
    long Sequence,
    ByteViewSource Source,
    int Offset,
    int MaxBytes,
    int TotalBytes,
    byte[] Bytes,
    bool Truncated,
    bool Unavailable,
    string? SourceNote,
    IReadOnlyList<ByteRegion> Regions,
    int? FocusOffset = null);

/// <summary>字节来源可用性（供来源切换与诊断展示）。</summary>
/// <param name="Source">来源。</param>
/// <param name="Available">是否可用。</param>
/// <param name="Reason">不可用原因。</param>
/// <param name="TotalBytes">可用时该来源总字节数。</param>
public sealed record ByteSourceInfo(ByteViewSource Source, bool Available, string? Reason, int TotalBytes);

/// <summary>选区格式化结果。</summary>
/// <param name="Text">格式化文本。</param>
/// <param name="Length">原始字节数。</param>
/// <param name="Format">格式化形式。</param>
/// <param name="Encoding">文本编码（Hex 形式无意义）。</param>
public sealed record ByteSelectionText(string Text, int Length, ByteSelectionFormat Format, ByteTextEncoding Encoding);

/// <summary>字节查找命中（偏移相对来源起点）。</summary>
/// <param name="Offset">命中起始偏移。</param>
/// <param name="Length">命中字节数（即模式长度）。</param>
public sealed record ByteFindHit(int Offset, int Length);

/// <summary>字节查找结果（单窗口内，最多返回请求命中数）。</summary>
/// <param name="Hits">命中列表（按偏移升序）。</param>
/// <param name="MoreAvailable">是否还有更多命中未返回（达到上限）。</param>
/// <param name="SearchedBytes">本次实际搜索的字节数。</param>
public sealed record ByteFindResult(IReadOnlyList<ByteFindHit> Hits, bool MoreAvailable, int SearchedBytes);

/// <summary>
/// 包字节视图服务（主文档 §5 / §24.2）：只读窗口分页、协议分区、选区格式化/复制与模式查找；
/// 不改写包数据、不记录字节或查找原文。来源不可用时返回明确原因与空字节（不返回伪数据）。
/// </summary>
public sealed class PacketBinaryViewService
{
    /// <summary>单次窗口默认字节数。</summary>
    public const int DefaultWindowBytes = 2048;

    /// <summary>单次窗口最大字节数（64 KB，§24.2 约束）。</summary>
    public const int MaxWindowBytes = 64 * 1024;

    private const int UdpHeaderLength = 8;
    private const int Ipv6HeaderLength = 40;

    /// <summary>重组流来源单次载入的字节上限（1 MB）：超过只保留前 1 MB 并在来源说明中标注真实流总长，避免单次翻窗拖入过大内存。</summary>
    private const int MaxReassembledStreamBytes = 1024 * 1024;

    private static readonly byte[] HexSeparator = " "u8.ToArray();

    private readonly PacketInspectionService _inspection;

    /// <summary>构造字节视图服务。</summary>
    /// <param name="inspection">单包检视服务（读取包记录与解析树）。</param>
    public PacketBinaryViewService(PacketInspectionService inspection)
    {
        ArgumentNullException.ThrowIfNull(inspection);
        _inspection = inspection;
    }

    /// <summary>按窗口读取包字节（起点夹到来源长度内，窗口上限 64 KB）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="offset">窗口起点（相对来源起点）。</param>
    /// <param name="maxBytes">窗口上限（≤0 用 <see cref="DefaultWindowBytes"/>，超过 64 KB 夹取）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<ByteWindow>> GetWindowAsync(long packetId, ByteViewSource source, int offset, int maxBytes, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            return Result<ByteWindow>.Failure(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
        }

        var resolved = await ResolveAsync(packetId, source, ct).ConfigureAwait(false);
        if (resolved.Error is not null)
        {
            return Result<ByteWindow>.Failure(resolved.Error);
        }

        if (resolved.UnavailableReason is not null)
        {
            return Result<ByteWindow>.Success(new ByteWindow(
                resolved.Inspection!.Record.Id,
                resolved.Inspection.Record.Sequence,
                source,
                Math.Max(offset, 0),
                ClampLimit(maxBytes),
                0,
                [],
                Truncated: false,
                Unavailable: true,
                SourceNote: resolved.UnavailableReason,
                Regions: []));
        }

        var bytes = resolved.Bytes;
        var windowStart = Math.Clamp(offset, 0, bytes.Length);
        var limit = ClampLimit(maxBytes);
        var take = Math.Min(limit, bytes.Length - windowStart);
        var slice = bytes.AsSpan(windowStart, take).ToArray();
        // 重组流自带「该包贡献区间」分区（相对来源起点），其余来源按已解析层的帧内偏移换算。
        var regions = resolved.Regions is { Count: > 0 } custom
            ? ClipRegions(custom, windowStart, take)
            : BuildRegions(resolved.Inspection!, resolved.BaseOffset + windowStart, take);
        return Result<ByteWindow>.Success(new ByteWindow(
            resolved.Inspection!.Record.Id,
            resolved.Inspection.Record.Sequence,
            source,
            windowStart,
            limit,
            bytes.Length,
            slice,
            Truncated: windowStart + take < bytes.Length,
            Unavailable: false,
            SourceNote: resolved.Note,
            Regions: regions,
            FocusOffset: resolved.FocusOffset));
    }

    /// <summary>按虚拟行号取窗（行号 0 起；等价于 offset = lineIndex × bytesPerLine）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="lineIndex">行号（0 起；负数夹为 0）。</param>
    /// <param name="bytesPerLine">每行字节数（≤0 按 16）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ByteWindow>> GetWindowAtLineAsync(long packetId, ByteViewSource source, int lineIndex, int bytesPerLine, CancellationToken ct)
    {
        var perLine = bytesPerLine <= 0 ? 16 : bytesPerLine;
        var offset = Math.Max(lineIndex, 0) * perLine;
        return GetWindowAsync(packetId, source, offset, perLine, ct);
    }

    /// <summary>按选区格式化字节（Hex / 文本）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="selection">选区（相对来源起点）。</param>
    /// <param name="format">输出形式。</param>
    /// <param name="encoding">文本编码（<see cref="ByteSelectionFormat.Text"/> 生效）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<ByteSelectionText>> FormatSelectionAsync(
        long packetId,
        ByteViewSource source,
        ByteRange selection,
        ByteSelectionFormat format,
        ByteTextEncoding encoding,
        CancellationToken ct)
    {
        var slice = await ResolveSelectionAsync(packetId, source, selection, ct).ConfigureAwait(false);
        if (slice.Error is not null)
        {
            return Result<ByteSelectionText>.Failure(slice.Error);
        }

        var text = FormatBytes(slice.Bytes, format, encoding);
        return Result<ByteSelectionText>.Success(new ByteSelectionText(text, slice.Bytes.Length, format, encoding));
    }

    /// <summary>
    /// 把选区格式化结果写入输出流（按 64 KB 分块；Hex 块间补一个空格，文本块按编码写入）。
    /// </summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="selection">选区（相对来源起点）。</param>
    /// <param name="format">输出形式。</param>
    /// <param name="encoding">文本编码。</param>
    /// <param name="output">目标流（不负责关闭）。</param>
    /// <param name="progress">已写字节数（格式化后）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<long>> CopySelectionToAsync(
        long packetId,
        ByteViewSource source,
        ByteRange selection,
        ByteSelectionFormat format,
        ByteTextEncoding encoding,
        Stream output,
        IProgress<long>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(output);
        var resolved = await ResolveAsync(packetId, source, ct).ConfigureAwait(false);
        if (resolved.Error is not null)
        {
            return Result<long>.Failure(resolved.Error);
        }

        if (ValidateSelection(resolved, selection) is { } invalid)
        {
            return Result<long>.Failure(invalid);
        }

        var textEncoding = ResolveEncoding(encoding);
        long written = 0;
        var first = true;
        var offset = selection.Offset;
        var remaining = selection.Length;
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            var take = Math.Min(MaxWindowBytes, remaining);
            var chunk = resolved.Bytes.AsSpan(offset, take).ToArray();
            if (format == ByteSelectionFormat.Hex)
            {
                if (!first)
                {
                    await output.WriteAsync(HexSeparator, ct).ConfigureAwait(false);
                    written += HexSeparator.Length;
                }

                var hex = System.Text.Encoding.ASCII.GetBytes(HexFormat.ToHex(chunk, upperCase: true, groupSize: 0));
                await output.WriteAsync(hex, ct).ConfigureAwait(false);
                written += hex.Length;
            }
            else
            {
                var text = HexFormat.ToText(chunk, encoding, out _, out _);
                var bytes = textEncoding.GetBytes(text);
                await output.WriteAsync(bytes, ct).ConfigureAwait(false);
                written += bytes.Length;
            }

            first = false;
            offset += take;
            remaining -= take;
            progress?.Report(written);
        }

        await output.FlushAsync(ct).ConfigureAwait(false);
        return Result<long>.Success(written);
    }

    /// <summary>
    /// 在来源窗口内按字节模式查找（Hex 或 UTF-8 文本），最多返回 <paramref name="maxHits"/> 条；
    /// 窗口上限 64 KB，命中偏移为相对来源起点的绝对偏移；不修改包字节、不记录模式原文。
    /// </summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="pattern">模式（Hex 串或文本）。</param>
    /// <param name="hexPattern"><c>true</c> 按 Hex 解析模式，<c>false</c> 按 UTF-8 文本。</param>
    /// <param name="windowOffset">搜索起点（相对来源起点）。</param>
    /// <param name="windowLength">搜索窗口长度（≤0 用 4096，最大 64 KB）。</param>
    /// <param name="maxHits">最多命中数（≤0 用 100）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<ByteFindResult>> FindAsync(
        long packetId,
        ByteViewSource source,
        string pattern,
        bool hexPattern,
        int windowOffset,
        int windowLength,
        int maxHits,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return Result<ByteFindResult>.Failure(new ErrorInfo(ErrorKind.Validation, "binary.find.empty_pattern", "查找模式不能为空。"));
        }

        byte[] needle;
        try
        {
            needle = hexPattern ? ProtocolToolbox.ParseHex(pattern) : System.Text.Encoding.UTF8.GetBytes(pattern);
        }
        catch (FormatException ex)
        {
            return Result<ByteFindResult>.Failure(new ErrorInfo(ErrorKind.Validation, "binary.find.invalid_pattern", $"查找模式非法：{ex.Message}"));
        }

        if (needle.Length == 0)
        {
            return Result<ByteFindResult>.Failure(new ErrorInfo(ErrorKind.Validation, "binary.find.empty_pattern", "查找模式不能为空。"));
        }

        var resolved = await ResolveAsync(packetId, source, ct).ConfigureAwait(false);
        if (resolved.Error is not null)
        {
            return Result<ByteFindResult>.Failure(resolved.Error);
        }

        if (resolved.UnavailableReason is not null)
        {
            return Result<ByteFindResult>.Failure(new ErrorInfo(ErrorKind.Unsupported, "binary.source_unavailable", resolved.UnavailableReason));
        }

        var length = windowLength <= 0 ? 4096 : Math.Min(windowLength, MaxWindowBytes);
        var start = Math.Clamp(windowOffset, 0, resolved.Bytes.Length);
        var take = Math.Min(length, resolved.Bytes.Length - start);
        ReadOnlySpan<byte> window = resolved.Bytes.AsSpan(start, take);
        var limit = maxHits <= 0 ? 100 : maxHits;
        var hits = new List<ByteFindHit>();
        var more = false;
        var index = 0;
        while (index <= window.Length - needle.Length)
        {
            ct.ThrowIfCancellationRequested();
            var found = window.Slice(index).IndexOf(needle);
            if (found < 0)
            {
                break;
            }

            var absolute = start + index + found;
            if (hits.Count >= limit)
            {
                more = true;
                break;
            }

            hits.Add(new ByteFindHit(absolute, needle.Length));
            index += found + needle.Length;
        }

        return Result<ByteFindResult>.Success(new ByteFindResult(hits, more, window.Length));
    }

    /// <summary>列出该包所有字节来源的可用性与长度。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<IReadOnlyList<ByteSourceInfo>>> GetSourcesAsync(long packetId, CancellationToken ct)
    {
        var result = new List<ByteSourceInfo>();
        foreach (var source in Enum.GetValues<ByteViewSource>())
        {
            var resolved = await ResolveAsync(packetId, source, ct).ConfigureAwait(false);
            if (resolved.Error is not null)
            {
                return Result<IReadOnlyList<ByteSourceInfo>>.Failure(resolved.Error);
            }

            result.Add(new ByteSourceInfo(
                source,
                resolved.UnavailableReason is null,
                resolved.UnavailableReason,
                resolved.UnavailableReason is null ? resolved.Bytes.Length : 0));
        }

        return Result<IReadOnlyList<ByteSourceInfo>>.Success(result);
    }

    private static int ClampLimit(int maxBytes) =>
        maxBytes <= 0 ? DefaultWindowBytes : Math.Min(maxBytes, MaxWindowBytes);

    private static string FormatBytes(byte[] bytes, ByteSelectionFormat format, ByteTextEncoding encoding) =>
        format == ByteSelectionFormat.Hex
            ? HexFormat.ToHex(bytes, upperCase: true, groupSize: 0)
            : HexFormat.ToText(bytes, encoding, out _, out _);

    private static System.Text.Encoding ResolveEncoding(ByteTextEncoding encoding) => encoding switch
    {
        ByteTextEncoding.Ascii => System.Text.Encoding.ASCII,
        ByteTextEncoding.Latin1 => System.Text.Encoding.Latin1,
        _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
    };

    private static ErrorInfo? ValidateSelection(ResolvedSource resolved, ByteRange selection)
    {
        if (resolved.Error is not null)
        {
            return resolved.Error;
        }

        if (resolved.UnavailableReason is not null)
        {
            return new ErrorInfo(ErrorKind.Unsupported, "binary.source_unavailable", resolved.UnavailableReason);
        }

        if (selection.Offset < 0 || selection.Length <= 0 || selection.End > resolved.Bytes.Length)
        {
            return new ErrorInfo(
                ErrorKind.Validation,
                "binary.selection.invalid",
                $"字节选区非法：偏移 {selection.Offset}，长度 {selection.Length}，来源总长 {resolved.Bytes.Length}。");
        }

        return null;
    }

    private async Task<(byte[] Bytes, ErrorInfo? Error)> ResolveSelectionAsync(
        long packetId,
        ByteViewSource source,
        ByteRange selection,
        CancellationToken ct)
    {
        var resolved = await ResolveAsync(packetId, source, ct).ConfigureAwait(false);
        var error = ValidateSelection(resolved, selection);
        return error is null ? (resolved.Bytes.AsSpan(selection.Offset, selection.Length).ToArray(), null) : ([], error);
    }

    private async Task<ResolvedSource> ResolveAsync(long packetId, ByteViewSource source, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            return ResolvedSource.Fail(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
        }

        var inspection = await _inspection.InspectAsync(packetId, ct).ConfigureAwait(false);
        if (inspection is null)
        {
            return ResolvedSource.Fail(new ErrorInfo(ErrorKind.NotFound, "app.packet.not_found", $"包不存在：{packetId}。"));
        }

        if (inspection.Record.Buffer is not { } buffer)
        {
            return ResolvedSource.Fail(new ErrorInfo(ErrorKind.NotFound, "app.packet.no_bytes", $"包 {packetId} 没有可用字节（可能已被释放）。"));
        }

        switch (source)
        {
            case ByteViewSource.RawFrame:
                return ResolvedSource.Available(inspection, buffer.Memory.ToArray(), 0, null);
            case ByteViewSource.TransportPayload:
                if (!TryTransportPayload(inspection, buffer, out var payload, out var baseOffset, out var reason))
                {
                    return ResolvedSource.Unavailable(inspection, reason);
                }

                return ResolvedSource.Available(inspection, payload.ToArray(), baseOffset, $"载荷起点 = 帧内偏移 0x{baseOffset:X4}（链路/IP/传输头之后）");
            case ByteViewSource.ReassembledStream:
                return await ResolveReassembledStreamAsync(inspection, ct).ConfigureAwait(false);
            case ByteViewSource.DecryptedAppLayer:
                return ResolvedSource.Unavailable(inspection, "该包没有可用明文（需会话密钥解锁，且用户显式开启明文显示）。");
            default:
                return ResolvedSource.Unavailable(inspection, "改包预览仅在改包工作台由 ModificationService.Preview 提供。");
        }
    }

    /// <summary>
    /// 解析 TCP 重组流来源：按流重放同流包的 TCP 段（与 <c>FollowStreamService</c> 共用 <see cref="TcpStreamTracker"/> 口径），
    /// 返回该包所在方向的连续重组字节（0 = 流起点，最多保留 <see cref="MaxReassembledStreamBytes"/>），
    /// 并用 <see cref="ByteRegionKind.PacketContribution"/> 标出本包载荷在流内的字节区间。
    /// 非 TCP 流、无载荷控制段不给伪字节；缺口 / 乱序 / 重传在来源说明中如实标注。
    /// </summary>
    private async Task<ResolvedSource> ResolveReassembledStreamAsync(PacketInspection inspection, CancellationToken ct)
    {
        var record = inspection.Record;
        if (record.FlowKey is not { } ownKey || record.FlowId is not { } flowId || flowId <= 0)
        {
            return ResolvedSource.Unavailable(inspection, "该包未归属任何流（非 TCP / UDP 或流表未建立），无法查看重组流。");
        }

        if (ownKey.Transport != ProtocolId.Tcp)
        {
            return ResolvedSource.Unavailable(inspection, "仅 TCP 流支持重组流（UDP 为数据报，无重组流）。");
        }

        if (record.SessionId <= 0)
        {
            return ResolvedSource.Unavailable(inspection, "该包缺少会话归属，无法重放所属流。");
        }

        var packets = await LoadFlowPacketsAsync(record.SessionId, flowId, ct).ConfigureAwait(false);
        if (packets.Count == 0)
        {
            return ResolvedSource.Unavailable(inspection, $"会话 {record.SessionId} 中未找到流 {flowId} 的包记录。");
        }

        var referenceKey = packets[0].FlowKey ?? ownKey;
        var pipeline = _inspection.Pipeline;
        var tracker = new TcpStreamTracker();
        var forward = new MemoryStream();
        var reverse = new MemoryStream();
        long forwardTotal = 0, reverseTotal = 0;
        uint? forwardBase = null, reverseBase = null;
        var targetFound = false;
        long targetOffset = 0;
        var targetLength = 0;
        var targetRetransmission = false;
        var targetOutOfOrder = false;
        var targetDirection = ownKey == referenceKey ? FlowDirection.Forward : FlowDirection.Reverse;

        foreach (var packet in packets)
        {
            ct.ThrowIfCancellationRequested();
            if (packet.Buffer is null || packet.FlowKey is not { } key)
            {
                continue;
            }

            var dissection = pipeline.Run(packet.Buffer, packet.Id);
            var tcpNode = dissection.Layer("tcp");
            if (tcpNode is null || !TransportPayload.TryReadTcpSegment(tcpNode, packet.Buffer.Memory, packet.Timestamp, out var segment))
            {
                continue;
            }

            var direction = key == referenceKey ? FlowDirection.Forward : FlowDirection.Reverse;
            // 单向流起点 = 该方向首个被喂入段的载荷起点序号（与 TcpReassembler.Start 的 dataSeq 一致），后续按 32 位回绕安全差值换算流内偏移。
            var dataSeq = segment.Sequence + (segment.IsSyn ? 1u : 0u);
            if (direction == FlowDirection.Forward)
            {
                forwardBase ??= dataSeq;
            }
            else
            {
                reverseBase ??= dataSeq;
            }

            var result = tracker.OnSegment(direction, segment);
            if (direction == FlowDirection.Forward)
            {
                foreach (var chunk in result.NewData)
                {
                    AppendCapped(forward, ref forwardTotal, chunk.Span);
                }
            }
            else
            {
                foreach (var chunk in result.NewData)
                {
                    AppendCapped(reverse, ref reverseTotal, chunk.Span);
                }
            }

            if (packet.Id != record.Id)
            {
                continue;
            }

            var baseSeq = direction == FlowDirection.Forward ? forwardBase!.Value : reverseBase!.Value;
            targetFound = true;
            targetDirection = direction;
            targetOffset = unchecked((int)(dataSeq - baseSeq));
            targetLength = segment.Payload.Length;
            targetRetransmission = result.IsRetransmission && !result.OutOfOrder;
            targetOutOfOrder = result.OutOfOrder;
        }

        if (!targetFound)
        {
            return ResolvedSource.Unavailable(inspection, "未能从该包读取 TCP 段信息，无法定位其在重组流中的区间。");
        }

        if (targetLength <= 0)
        {
            return ResolvedSource.Unavailable(inspection, "该包没有 TCP 载荷（纯控制段 / 空载荷），在重组流中没有字节区间。");
        }

        var isForward = targetDirection == FlowDirection.Forward;
        var stream = isForward ? forward : reverse;
        var streamTotal = isForward ? forwardTotal : reverseTotal;
        var bytes = stream.ToArray();
        var gaps = (isForward ? tracker.Forward : tracker.Reverse).Gaps.Count;
        var regionStart = targetOffset <= 0 ? 0 : (int)Math.Min(targetOffset, bytes.Length);
        var regionLength = targetOffset < 0 ? 0 : Math.Min(targetLength, bytes.Length - regionStart);
        var notes = new List<string>(4)
        {
            $"流内偏移 0x{Math.Max(targetOffset, 0):X4}（{targetLength} B，{(isForward ? "正向" : "反向")}，0 = 流起点）",
        };
        notes.Add(streamTotal > bytes.Length
            ? $"流总长 {streamTotal} B，超出 {MaxReassembledStreamBytes / 1024} KB 上限仅保留前 {bytes.Length} B"
            : $"流总长 {bytes.Length} B");
        if (gaps > 0)
        {
            notes.Add($"存在 {gaps} 处未补齐缺口");
        }

        if (targetOutOfOrder)
        {
            notes.Add("乱序段（按序号归位）");
        }
        else if (targetRetransmission)
        {
            notes.Add("重传 / 重复段");
        }

        if (regionLength < targetLength)
        {
            notes.Add(regionLength > 0
                ? $"本包仅前 {regionLength} B 在保留窗口内"
                : "本包字节未包含在保留窗口中");
        }

        List<ByteRegion>? regions = regionLength > 0
            ? [new ByteRegion(ByteRegionKind.PacketContribution, regionStart, regionLength)]
            : null;
        return ResolvedSource.Available(inspection, bytes, 0, string.Join(" · ", notes), regions, regionLength > 0 ? regionStart : null);
    }

    /// <summary>按流 ID 分页读取会话内该流全部包（按序号升序，口径同 <c>FollowStreamService</c>）。</summary>
    private async Task<List<PacketRecord>> LoadFlowPacketsAsync(long sessionId, long flowId, CancellationToken ct)
    {
        var packets = new List<PacketRecord>();
        long? after = null;
        while (true)
        {
            var count = 0;
            await foreach (var packet in _inspection.Store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit, FlowId: flowId), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                packets.Add(packet);
                after = packet.Sequence;
                count++;
            }

            if (count < PacketQuery.MaxLimit)
            {
                return packets;
            }
        }
    }

    /// <summary>向重组流缓冲追加新数据：总计数照常累加，缓冲最多写 <see cref="MaxReassembledStreamBytes"/> 字节。</summary>
    private static void AppendCapped(MemoryStream stream, ref long total, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return;
        }

        total += data.Length;
        var room = MaxReassembledStreamBytes - (int)stream.Length;
        if (room <= 0)
        {
            return;
        }

        stream.Write(data[..Math.Min(room, data.Length)]);
    }

    /// <summary>把「相对来源起点」的自定义分区裁剪到当前窗口（输出偏移相对窗口起点）。</summary>
    private static List<ByteRegion> ClipRegions(IReadOnlyList<ByteRegion> regions, int windowStart, int byteCount)
    {
        var clipped = new List<ByteRegion>(regions.Count);
        if (byteCount <= 0)
        {
            return clipped;
        }

        var windowEnd = windowStart + byteCount;
        foreach (var region in regions)
        {
            var start = Math.Max(region.Offset, windowStart);
            var stop = Math.Min(region.Offset + region.Length, windowEnd);
            if (stop > start)
            {
                clipped.Add(new ByteRegion(region.Kind, start - windowStart, stop - start));
            }
        }

        return clipped;
    }

    private static bool TryTransportPayload(
        PacketInspection inspection,
        PacketBuffer buffer,
        out ReadOnlyMemory<byte> bytes,
        out int start,
        out string reason)
    {
        bytes = ReadOnlyMemory<byte>.Empty;
        start = 0;
        var dissection = inspection.Dissection;
        var transport = dissection?.Layer("tcp") ?? dissection?.Layer("udp");
        if (transport is null)
        {
            reason = "无传输层载荷（非 TCP/UDP、IP 分片或解析未到达传输层）。";
            return false;
        }

        start = transport.Offset + transport.Length;
        var declared = transport.Id == ProtocolId.Tcp
            ? FieldValue(transport, "tcp.len")
            : FieldValue(transport, "udp.length") - UdpHeaderLength;
        var length = declared > 0 ? declared : buffer.CapturedLength - start;
        var take = Math.Min(length, buffer.CapturedLength - start);
        if (start < 0 || take <= 0)
        {
            reason = "该包没有传输层载荷（空载荷）。";
            return false;
        }

        bytes = buffer.Memory.Slice(start, take);
        reason = string.Empty;
        return true;
    }

    private static int FieldValue(ProtocolNode node, string filterName) =>
        node.Field(filterName)?.Value is { } value ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;

    private static int DeclaredFrameEnd(ProtocolNode? network)
    {
        if (network is null)
        {
            return 0;
        }

        var declared = network.FilterName switch
        {
            "ip" => FieldValue(network, "ip.len"),
            "ipv6" => Ipv6HeaderLength + FieldValue(network, "ipv6.plen"),
            _ => 0,
        };
        return declared > 0 ? network.Offset + declared : 0;
    }

    private static List<ByteRegion> BuildRegions(PacketInspection inspection, int baseOffset, int byteCount)
    {
        var regions = new List<ByteRegion>(4);
        if (inspection.Dissection is not { } dissection || byteCount <= 0)
        {
            return regions;
        }

        var frameEnd = Math.Min(inspection.Record.Buffer?.CapturedLength ?? baseOffset + byteCount, baseOffset + byteCount);
        var eth = dissection.Layer("eth");
        var net = dissection.Layer("ip") ?? dissection.Layer("ipv6");
        var trans = dissection.Layer("tcp") ?? dissection.Layer("udp");

        var netStart = net?.Offset ?? trans?.Offset ?? frameEnd;
        var transStart = trans?.Offset ?? frameEnd;
        var transEnd = trans is null ? transStart : transStart + trans.Length;
        var appStart = trans is null ? netStart : transEnd;
        var declaredEnd = DeclaredFrameEnd(net);
        var contentEnd = declaredEnd > 0 ? Math.Min(declaredEnd, frameEnd) : frameEnd;

        Add(ByteRegionKind.Link, eth?.Offset ?? int.MinValue, netStart);
        Add(ByteRegionKind.Network, net?.Offset ?? int.MinValue, trans is null ? frameEnd : transStart);
        Add(ByteRegionKind.Transport, transStart, transEnd);
        Add(ByteRegionKind.App, appStart, contentEnd);
        Add(ByteRegionKind.Padding, Math.Max(contentEnd, appStart), frameEnd);
        return regions;

        void Add(ByteRegionKind kind, int frameStart, int frameStop)
        {
            if (frameStart == int.MinValue || frameStop <= frameStart)
            {
                return;
            }

            var start = Math.Max(frameStart - baseOffset, 0);
            var stop = Math.Min(frameStop - baseOffset, byteCount);
            if (stop <= start)
            {
                return;
            }

            regions.Add(new ByteRegion(kind, start, stop - start));
        }
    }

    private sealed record ResolvedSource(
        PacketInspection? Inspection,
        byte[] Bytes,
        int BaseOffset,
        string? Note,
        string? UnavailableReason,
        ErrorInfo? Error,
        IReadOnlyList<ByteRegion>? Regions = null,
        int? FocusOffset = null)
    {
        public static ResolvedSource Fail(ErrorInfo error) => new(null, [], 0, null, null, error);

        public static ResolvedSource Available(
            PacketInspection inspection,
            byte[] bytes,
            int baseOffset,
            string? note,
            IReadOnlyList<ByteRegion>? regions = null,
            int? focusOffset = null) =>
            new(inspection, bytes, baseOffset, note, null, null, regions, focusOffset);

        public static ResolvedSource Unavailable(PacketInspection inspection, string reason) =>
            new(inspection, [], 0, null, reason, null);
    }
}
