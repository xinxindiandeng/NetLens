namespace NetLens.Modules.Flows;

using System.Text;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>追踪流文本格式化：按方向输出重组字节（文本或 Hex 转储）与 UDP 数据报，纯函数可单测。</summary>
public static class StreamFollowFormatter
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>格式化追踪流输出。</summary>
    public static string Format(FollowStreamInput input, FollowFormatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var effective = options ?? new FollowFormatOptions();
        var builder = new StringBuilder(1024);
        builder.Append("===== 流 ").Append(input.FlowId).Append('：').Append(input.Key.ToString())
            .Append('（').Append(input.Application).Append("，共 ").Append(input.PacketCount).Append(" 包）=====")
            .Append('\n');

        var showForward = effective.Only is null or FlowDirection.Forward;
        var showReverse = effective.Only is null or FlowDirection.Reverse;
        if (input.Datagrams.Count > 0)
        {
            if (showForward)
            {
                AppendDatagrams(builder, input, FlowDirection.Forward, effective);
            }

            if (showReverse)
            {
                AppendDatagrams(builder, input, FlowDirection.Reverse, effective);
            }
        }
        else
        {
            if (showForward)
            {
                AppendTcpSection(builder, "正向 A", input.Key.Src, input.Key.SrcPort, input.Key.Dst, input.Key.DstPort, input.Forward, input.ForwardGaps, effective);
            }

            if (showReverse)
            {
                AppendTcpSection(builder, "反向 B", input.Key.Dst, input.Key.DstPort, input.Key.Src, input.Key.SrcPort, input.Reverse, input.ReverseGaps, effective);
            }
        }

        return builder.ToString();
    }

    /// <summary>按严格 UTF-8 解码，失败回退 Latin-1。</summary>
    public static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static void AppendTcpSection(
        StringBuilder builder,
        string label,
        System.Net.IPAddress src,
        int srcPort,
        System.Net.IPAddress dst,
        int dstPort,
        ReadOnlyMemory<byte> data,
        IReadOnlyList<StreamGap> gaps,
        FollowFormatOptions options)
    {
        builder.Append("--- ").Append(label).Append('：').Append(new Endpoint(src, srcPort)).Append(" → ").Append(new Endpoint(dst, dstPort))
            .Append('（').Append(data.Length).Append(" 字节，缺口 ").Append(gaps.Count).Append(" 个）---\n");
        if (gaps.Count > 0)
        {
            builder.Append("缺口区间：");
            for (var i = 0; i < gaps.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                builder.Append(gaps[i].Start).Append("..").Append(gaps[i].End);
            }

            builder.Append('\n');
        }

        AppendPayload(builder, data.Span, options);
    }

    private static void AppendDatagrams(StringBuilder builder, FollowStreamInput input, FlowDirection direction, FollowFormatOptions options)
    {
        var (src, srcPort, dst, dstPort) = direction == FlowDirection.Forward
            ? (input.Key.Src, input.Key.SrcPort, input.Key.Dst, input.Key.DstPort)
            : (input.Key.Dst, input.Key.DstPort, input.Key.Src, input.Key.SrcPort);
        var count = 0;
        long total = 0;
        foreach (var datagram in input.Datagrams)
        {
            if (datagram.Direction == direction)
            {
                count++;
                total += datagram.Payload.Length;
            }
        }

        var label = direction == FlowDirection.Forward ? "正向 A" : "反向 B";
        builder.Append("--- ").Append(label).Append('：').Append(new Endpoint(src, srcPort)).Append(" → ").Append(new Endpoint(dst, dstPort))
            .Append('（').Append(count).Append(" 个数据报，").Append(total).Append(" 字节）---\n");
        var remaining = options.MaxBytes;
        foreach (var datagram in input.Datagrams)
        {
            if (datagram.Direction != direction)
            {
                continue;
            }

            builder.Append("[#").Append(datagram.Index).Append(' ').Append(datagram.Timestamp.ToLocalTime().ToString("HH:mm:ss.fff"))
                .Append(' ').Append(datagram.Payload.Length).Append(" 字节]\n");
            if (remaining <= 0)
            {
                builder.Append("…（已截断）\n");
                break;
            }

            var slice = datagram.Payload.Length <= remaining ? datagram.Payload : datagram.Payload[..remaining];
            remaining -= slice.Length;
            AppendPayload(builder, slice.Span, options with { MaxBytes = int.MaxValue });
        }
    }

    private static void AppendPayload(StringBuilder builder, ReadOnlySpan<byte> data, FollowFormatOptions options)
    {
        if (data.IsEmpty)
        {
            builder.Append("（无数据）\n");
            return;
        }

        var truncated = data.Length > options.MaxBytes;
        var visible = truncated ? data[..options.MaxBytes] : data;
        if (options.IncludeHex)
        {
            AppendHex(builder, visible);
        }
        else
        {
            builder.Append(DecodeText(visible));
            if (visible.Length > 0 && visible[^1] != (byte)'\n')
            {
                builder.Append('\n');
            }
        }

        if (truncated)
        {
            builder.Append("…（已截断，仅显示前 ").Append(visible.Length).Append(" 字节，共 ").Append(data.Length).Append(" 字节）\n");
        }
    }

    private static void AppendHex(StringBuilder builder, ReadOnlySpan<byte> bytes)
    {
        const int perLine = 16;
        for (var offset = 0; offset < bytes.Length; offset += perLine)
        {
            var line = bytes.Slice(offset, Math.Min(perLine, bytes.Length - offset));
            var hex = HexFormat.ToHex(line, upperCase: false, groupSize: 8);
            builder.Append(HexFormat.FormatOffset(offset, 16, 8)).Append("  ").Append(hex);
            builder.Append(' ', Math.Max(1, 49 - hex.Length));
            builder.Append(HexFormat.ToText(line, ByteTextEncoding.Ascii, out _, out _)).Append('\n');
        }
    }
}
