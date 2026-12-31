namespace NetLens.UI;

using System.Net;

/// <summary>
/// 工作台派生数据的视图层排序（F201「UI 列头排序仅视图」）：只对已派生出的行列表重排，
/// 不改底层存储顺序、不改包序号、不回写任何数据；实时追加时由页面决定是否整表替换。
/// </summary>
internal static partial class TrafficAnalysis
{
    /// <summary>数据包表支持的排序键（与 <c>CapturePage</c> 列头 <c>UiColumn.SortKey</c> 一一对应）。</summary>
    public static readonly IReadOnlyList<string> PacketSortKeys =
    [
        "time",
        "srcIp",
        "srcPort",
        "dstIp",
        "dstPort",
        "protocol",
        "size",
        "info",
    ];

    /// <summary>会话表支持的排序键（与 <c>CapturePage</c> 列头 <c>UiColumn.SortKey</c> 一一对应）。</summary>
    public static readonly IReadOnlyList<string> FlowSortKeys =
    [
        "ep1",
        "ep2",
        "process",
        "proto",
        "start",
        "bytes",
        "domains",
    ];

    /// <summary>按列键对数据包视图行排序；未知键或空键原样返回（不复制列表）。</summary>
    /// <param name="rows">数据包视图行。</param>
    /// <param name="sortKey">排序键（见 <see cref="PacketSortKeys"/>）。</param>
    /// <param name="desc">是否降序。</param>
    /// <returns>排序后的行列表（稳定排序；相等键保持输入顺序）。</returns>
    public static IReadOnlyList<NicPacketRow> SortPacketRows(IReadOnlyList<NicPacketRow> rows, string sortKey, bool desc)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count <= 1 || string.IsNullOrEmpty(sortKey))
        {
            return rows;
        }

        Comparison<NicPacketRow>? comparison = sortKey switch
        {
            // 时间：按原始时间戳（不是显示文本 "HH:mm:ss.fff"），跨天抓包也不会排错。
            "time" => static (a, b) => a.Packet.Timestamp.CompareTo(b.Packet.Timestamp),
            // IP：按地址字节比较（10.0.0.9 排在 10.0.0.10 之前，而非字典序的 "10" < "9"）。
            "srcIp" => static (a, b) => CompareIp(a.Endpoints.SrcIp, b.Endpoints.SrcIp),
            "dstIp" => static (a, b) => CompareIp(a.Endpoints.DstIp, b.Endpoints.DstIp),
            // 端口：按整数比较（"80" < "443" < "8080"）；非数字占位（"—"）按 -1 排最前。
            "srcPort" => static (a, b) => ComparePort(a.Endpoints.SrcPort, b.Endpoints.SrcPort),
            "dstPort" => static (a, b) => ComparePort(a.Endpoints.DstPort, b.Endpoints.DstPort),
            "protocol" => static (a, b) => string.Compare(a.ProtoLabel, b.ProtoLabel, StringComparison.Ordinal),
            "size" => static (a, b) => a.Packet.CapturedLength.CompareTo(b.Packet.CapturedLength),
            "info" => static (a, b) => string.CompareOrdinal(a.Info, b.Info),
            _ => null,
        };
        return comparison is null ? rows : Sorted(rows, comparison, desc);
    }

    /// <summary>按列键对会话视图行排序；未知键或空键原样返回（不复制列表）。</summary>
    /// <param name="rows">会话视图行。</param>
    /// <param name="sortKey">排序键（见 <see cref="FlowSortKeys"/>）。</param>
    /// <param name="desc">是否降序。</param>
    /// <returns>排序后的行列表（稳定排序）。</returns>
    public static IReadOnlyList<NicFlowRow> SortFlowRows(IReadOnlyList<NicFlowRow> rows, string sortKey, bool desc)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count <= 1 || string.IsNullOrEmpty(sortKey))
        {
            return rows;
        }

        Comparison<NicFlowRow>? comparison = sortKey switch
        {
            "ep1" => static (a, b) => CompareEndpoint(a.Ep1, b.Ep1),
            "ep2" => static (a, b) => CompareEndpoint(a.Ep2, b.Ep2),
            "process" => static (a, b) => string.CompareOrdinal(a.ProcessName, b.ProcessName),
            "proto" => static (a, b) =>
            {
                var byLabel = string.CompareOrdinal(a.ProtoLabel, b.ProtoLabel);
                return byLabel != 0 ? byLabel : string.CompareOrdinal(a.Transport, b.Transport);
            },
            // 开始时间：按首包时间戳而非显示文本 "HH:mm:ss.fff"。
            "start" => static (a, b) => a.FirstPacket.Timestamp.CompareTo(b.FirstPacket.Timestamp),
            "bytes" => static (a, b) =>
            {
                var byBytes = a.Bytes.CompareTo(b.Bytes);
                return byBytes != 0 ? byBytes : a.Packets.CompareTo(b.Packets);
            },
            "domains" => static (a, b) => string.CompareOrdinal(a.Domains, b.Domains),
            _ => null,
        };
        return comparison is null ? rows : Sorted(rows, comparison, desc);
    }

    /// <summary>稳定排序（LINQ <c>OrderBy</c> 为保证稳定性的归并排序）：相等键保持输入顺序。</summary>
    /// <typeparam name="T">行类型。</typeparam>
    /// <param name="rows">输入行。</param>
    /// <param name="comparison">升序比较器。</param>
    /// <param name="desc">是否反转为降序。</param>
    private static IReadOnlyList<T> Sorted<T>(IReadOnlyList<T> rows, Comparison<T> comparison, bool desc)
    {
        var comparer = Comparer<T>.Create(desc ? (a, b) => comparison(b, a) : comparison);
        return [.. rows.OrderBy(row => row, comparer)];
    }

    /// <summary>端点文本比较：<c>ip:port</c> 先按 IP 再按端口，避免按字符串把端口顺序排乱。</summary>
    /// <param name="left">端点 1。</param>
    /// <param name="right">端点 2。</param>
    private static int CompareEndpoint(string left, string right)
    {
        var (leftIp, leftPort) = SplitEndpoint(left);
        var (rightIp, rightPort) = SplitEndpoint(right);
        var byIp = CompareIp(leftIp, rightIp);
        return byIp != 0 ? byIp : ComparePort(leftPort, rightPort);
    }

    /// <summary>端口文本 → 整数比较；非数字（如占位「—」）按 -1 处理。</summary>
    /// <param name="left">端口文本 1。</param>
    /// <param name="right">端口文本 2。</param>
    private static int ComparePort(string left, string right)
    {
        var a = int.TryParse(left, out var leftValue) ? leftValue : -1;
        var b = int.TryParse(right, out var rightValue) ? rightValue : -1;
        return a.CompareTo(b);
    }

    /// <summary>
    /// IP 文本 → 地址字节比较：可解析时按地址族与字节序（IPv4 4 字节 / IPv6 16 字节）比较，
    /// 可解析者排在不可解析者（占位「—」）之前，其余退回字典序。
    /// </summary>
    /// <param name="left">IP 文本 1。</param>
    /// <param name="right">IP 文本 2。</param>
    private static int CompareIp(string left, string right)
    {
        var leftOk = IPAddress.TryParse(left, out var leftAddress);
        var rightOk = IPAddress.TryParse(right, out var rightAddress);
        if (leftOk && rightOk)
        {
            var a = leftAddress!.GetAddressBytes();
            var b = rightAddress!.GetAddressBytes();
            var count = Math.Min(a.Length, b.Length);
            for (var i = 0; i < count; i++)
            {
                var diff = a[i].CompareTo(b[i]);
                if (diff != 0)
                {
                    return diff;
                }
            }

            return a.Length.CompareTo(b.Length);
        }

        if (leftOk != rightOk)
        {
            return leftOk ? -1 : 1;
        }

        return string.CompareOrdinal(left, right);
    }
}
