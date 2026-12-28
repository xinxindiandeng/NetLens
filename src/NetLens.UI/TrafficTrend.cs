namespace NetLens.UI;

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NetLens.Application.Dto;

/// <summary>流量趋势单桶（一秒）：桶起点、包数、捕获字节数（参考 easytshark「监控网卡流量趋势」）。</summary>
/// <param name="Start">桶起点（UTC 整秒）。</param>
/// <param name="Packets">该秒内捕获的包数。</param>
/// <param name="Bytes">该秒内捕获字节数（<see cref="PacketRowDto.CapturedLength"/> 之和）。</param>
internal sealed record TrendBucket(DateTimeOffset Start, int Packets, long Bytes);

/// <summary>
/// 最近窗口的网卡流量趋势摘要：固定长度的秒桶数组 + 汇总读数。
/// 纯数据对象，由 <see cref="TrafficTrend.Build"/> 从包列表派生，不做采样与持久化（CH22：只影响显示）。
/// </summary>
/// <param name="WindowSeconds">窗口秒数（桶数）。</param>
/// <param name="Buckets">按时间升序排列的秒桶（空秒补零，固定长度）。</param>
/// <param name="TotalPackets">窗口内总包数。</param>
/// <param name="TotalBytes">窗口内总字节数。</param>
/// <param name="PeakPackets">单秒最大包数。</param>
/// <param name="PeakBytes">单秒最大字节数。</param>
internal sealed record TrendSummary(
    int WindowSeconds,
    IReadOnlyList<TrendBucket> Buckets,
    int TotalPackets,
    long TotalBytes,
    int PeakPackets,
    long PeakBytes)
{
    /// <summary>最新一秒的包数（当前包速率，包/秒）。</summary>
    public int LatestPackets => Buckets.Count == 0 ? 0 : Buckets[^1].Packets;

    /// <summary>最新一秒的字节数（当前吞吐，字节/秒）。</summary>
    public long LatestBytes => Buckets.Count == 0 ? 0 : Buckets[^1].Bytes;
}

/// <summary>
/// 网卡流量趋势纯计算（参考 easytshark「支持监控网卡流量趋势」）：把包时间戳按秒归桶，
/// 返回固定长度窗口的每秒包 / 字节读数；时间戳早于窗口的包丢弃，晚于 <c>now</c> 的包（在途或时钟偏差）归入末桶。
/// </summary>
internal static class TrafficTrend
{
    /// <summary>默认窗口：最近 60 秒（60 根柱，每根 1 秒）。</summary>
    public const int DefaultWindowSeconds = 60;

    /// <summary>按秒归桶生成流量趋势。</summary>
    /// <param name="packets">包列表（可空；空列表得到全零窗口）。</param>
    /// <param name="now">当前时刻（作为窗口右边界，内部取整到秒）。</param>
    /// <param name="windowSeconds">窗口秒数（必须大于 0）。</param>
    /// <returns>固定长度窗口的秒桶摘要。</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowSeconds"/> 不大于 0。</exception>
    public static TrendSummary Build(IReadOnlyList<PacketRowDto>? packets, DateTimeOffset now, int windowSeconds = DefaultWindowSeconds)
    {
        if (windowSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSeconds), "窗口秒数必须大于 0。");
        }

        // 锚点取 now 所在整秒（UTC），窗口覆盖 [锚点-(N-1)秒, 锚点+1秒)，保证「最新一项」是当前这一秒。
        var nowUtcTicks = now.ToUniversalTime().UtcTicks;
        var anchorTicks = nowUtcTicks - (nowUtcTicks % TimeSpan.TicksPerSecond);
        var startTicks = anchorTicks - ((windowSeconds - 1L) * TimeSpan.TicksPerSecond);

        var packetsPerBucket = new int[windowSeconds];
        var bytesPerBucket = new long[windowSeconds];
        var totalPackets = 0;
        var totalBytes = 0L;
        if (packets is not null)
        {
            foreach (var packet in packets)
            {
                var ticks = packet.Timestamp.ToUniversalTime().UtcTicks;
                if (ticks < startTicks)
                {
                    // 早于窗口的旧包不参与趋势（不回溯历史，只看最近窗口）。
                    continue;
                }

                var index = (int)((ticks - startTicks) / TimeSpan.TicksPerSecond);
                if (index >= windowSeconds)
                {
                    // 时间戳落在当前秒之后（抓包在途 / 时钟偏差）：归入末桶，避免当前流量被隐藏。
                    index = windowSeconds - 1;
                }

                var length = Math.Max(0, packet.CapturedLength);
                packetsPerBucket[index]++;
                bytesPerBucket[index] += length;
                totalPackets++;
                totalBytes += length;
            }
        }

        var buckets = new TrendBucket[windowSeconds];
        var peakPackets = 0;
        var peakBytes = 0L;
        for (var i = 0; i < windowSeconds; i++)
        {
            buckets[i] = new TrendBucket(
                new DateTimeOffset(startTicks + (i * TimeSpan.TicksPerSecond), TimeSpan.Zero),
                packetsPerBucket[i],
                bytesPerBucket[i]);
            peakPackets = Math.Max(peakPackets, packetsPerBucket[i]);
            peakBytes = Math.Max(peakBytes, bytesPerBucket[i]);
        }

        return new TrendSummary(windowSeconds, buckets, totalPackets, totalBytes, peakPackets, peakBytes);
    }

    /// <summary>字节速率文本（B/s → KB/s → MB/s，保留 1 位小数；0 显示 <c>0 B/s</c>）。</summary>
    /// <param name="bytesPerSecond">每秒字节数。</param>
    public static string FormatByteRate(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return "0 B/s";
        }

        if (bytesPerSecond < 1024)
        {
            return $"{bytesPerSecond.ToString(CultureInfo.InvariantCulture)} B/s";
        }

        if (bytesPerSecond < 1024L * 1024)
        {
            return (bytesPerSecond / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB/s";
        }

        return (bytesPerSecond / (1024d * 1024)).ToString("0.#", CultureInfo.InvariantCulture) + " MB/s";
    }
}

/// <summary>
/// 流量趋势条（自绘）：最近窗口每桶一根竖柱（高度按字节数归一到峰值），贴在抓包工作台视图栏右侧；
/// 控件本身只负责画，不持有定时器——由 <see cref="CapturePage"/> 在每轮刷新时调用 <see cref="Update"/> 推入摘要。
/// </summary>
internal sealed class TrafficTrendStrip : Control
{
    /// <summary>默认宽度（60 根柱约每根 2.8 px）。</summary>
    public const double DefaultWidth = 168;

    /// <summary>默认高度。</summary>
    public const double DefaultHeight = 22;

    private TrendBucket[] _buckets = [];
    private long _peakBytes;

    /// <summary>构造趋势条（尺寸固定、不参与焦点）。</summary>
    public TrafficTrendStrip()
    {
        Width = DefaultWidth;
        Height = DefaultHeight;
        Focusable = false;
    }

    /// <summary>最近一次推入的摘要（测试与诊断用；未更新过为 <c>null</c>）。</summary>
    public TrendSummary? LastSummary { get; private set; }

    /// <summary>推入新的趋势摘要并重绘。</summary>
    /// <param name="summary">趋势摘要。</param>
    public void Update(TrendSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        LastSummary = summary;
        _buckets = summary.Buckets as TrendBucket[] ?? [.. summary.Buckets];
        _peakBytes = summary.PeakBytes;
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var palette = Ui.P;
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // 底部基线（无数据时也能看出趋势条占位）。
        context.DrawRectangle(palette.Divider, null, new Rect(0, height - 1, width, 1));
        if (_buckets.Length == 0)
        {
            return;
        }

        var slot = width / _buckets.Length;
        var barWidth = Math.Max(1, slot - 1);
        var max = Math.Max(1, _peakBytes);
        for (var i = 0; i < _buckets.Length; i++)
        {
            var bytes = _buckets[i].Bytes;
            if (bytes <= 0)
            {
                continue;
            }

            var barHeight = Math.Max(1, (height - 2) * (bytes / (double)max));
            context.DrawRectangle(palette.Accent, null, new Rect(i * slot, height - 1 - barHeight, barWidth, barHeight));
        }
    }
}
