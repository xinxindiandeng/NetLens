namespace NetLens.Modules.Rules;

using NetLens.Kernel.Models;

/// <summary>
/// TCP 变长改包的序号补偿表（主文档 §13.4.3）：按（流键，方向）记录自某序号起的累计偏移 Δ，
/// 为同方向后续包生成补偿后的 seq，并按反向表补偿 ack。
/// </summary>
/// <remarks>
/// 上限：每方向最多 <see cref="MaxIntervalsPerDirection"/> 段、全表 <see cref="MaxEntries"/> 条、条目 <see cref="Ttl"/> 过期；
/// 溢出时 <see cref="Record"/> 返回 <see langword="false"/>，调用方 fail-closed（产出 <c>MOD.SEQ_TABLE_OVERFLOW</c>）。
/// 序号比较按 32 位回绕语义（<c>(int)(a - b)</c>）。
/// </remarks>
public sealed class SequenceAdjustmentTable
{
    /// <summary>每方向最多区间段数。</summary>
    public const int MaxIntervalsPerDirection = 256;

    /// <summary>全表最多条目数。</summary>
    public const int MaxEntries = 4096;

    /// <summary>条目存活时间。</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    private readonly Dictionary<(FlowKey Flow, PacketDirection Direction), List<Interval>> _intervals = [];
    private readonly Lock _gate = new();

    /// <summary>当前条目总数（含各方向区间段）。</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                var total = 0;
                foreach (var list in _intervals.Values)
                {
                    total += list.Count;
                }

                return total;
            }
        }
    }

    /// <summary>查询某（流，方向）的区间段数。</summary>
    /// <param name="flowKey">流键。</param>
    /// <param name="direction">方向。</param>
    public int CountFor(FlowKey flowKey, PacketDirection direction)
    {
        lock (_gate)
        {
            return _intervals.TryGetValue((flowKey, direction), out var list) ? list.Count : 0;
        }
    }

    /// <summary>登记自 <paramref name="originalSeq"/> 起后续字节序号整体偏移 <paramref name="delta"/>。</summary>
    /// <param name="flowKey">流键。</param>
    /// <param name="direction">方向。</param>
    /// <param name="originalSeq">源序号（被改包的首字节序号）。</param>
    /// <param name="delta">偏移量（正=变长，负=变短）。</param>
    /// <param name="at">登记时刻（用于 TTL）。</param>
    /// <returns>登记成功返回 <see langword="true"/>；超出上限返回 <see langword="false"/>。</returns>
    public bool Record(FlowKey flowKey, PacketDirection direction, uint originalSeq, int delta, DateTimeOffset at)
    {
        if (delta == 0)
        {
            return true;
        }

        lock (_gate)
        {
            PruneLocked(at);
            var key = (flowKey, direction);
            if (!_intervals.TryGetValue(key, out var list))
            {
                list = [];
                _intervals[key] = list;
            }

            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].Start == originalSeq)
                {
                    list[i] = new Interval(originalSeq, delta, at);
                    return true;
                }
            }

            if (list.Count >= MaxIntervalsPerDirection || TotalLocked() >= MaxEntries)
            {
                return false;
            }

            var index = 0;
            while (index < list.Count && CompareSeq(list[index].Start, originalSeq) < 0)
            {
                index++;
            }

            list.Insert(index, new Interval(originalSeq, delta, at));
            return true;
        }
    }

    /// <summary>查询某序号所在区间的累计 Δ（所有起点不晚于该序号的区间求和）。</summary>
    /// <param name="flowKey">流键。</param>
    /// <param name="direction">方向。</param>
    /// <param name="seq">序号。</param>
    public int DeltaAt(FlowKey flowKey, PacketDirection direction, uint seq)
    {
        lock (_gate)
        {
            if (!_intervals.TryGetValue((flowKey, direction), out var list) || list.Count == 0)
            {
                return 0;
            }

            var sum = 0;
            for (var i = 0; i < list.Count; i++)
            {
                if (CompareSeq(list[i].Start, seq) <= 0)
                {
                    sum += list[i].Delta;
                }
            }

            return sum;
        }
    }

    /// <summary>为同方向后续包生成补偿后的 (seq, ack)。</summary>
    /// <param name="flowKey">流键。</param>
    /// <param name="direction">包方向。</param>
    /// <param name="seq">原序号。</param>
    /// <param name="ack">原确认号（可空；为 <see langword="null"/> 或 0 时不补偿）。</param>
    /// <param name="at">查询时刻（用于 TTL 清理）。</param>
    /// <returns>补偿结果；序号落在已知区间之前（无法定位）时返回 <see langword="null"/>。</returns>
    public SequencePatch? Patch(FlowKey flowKey, PacketDirection direction, uint seq, uint? ack, DateTimeOffset at)
    {
        lock (_gate)
        {
            PruneLocked(at);
            if (!TryCompensateLocked(flowKey, direction, seq, out var newSeq))
            {
                return null;
            }

            uint? newAck = null;
            if (ack is { } value && value != 0)
            {
                var opposite = Opposite(direction);
                if (!TryCompensateLocked(flowKey, opposite, value, out var compensated))
                {
                    return null;
                }

                newAck = compensated;
            }

            return new SequencePatch(newSeq, newAck);
        }
    }

    /// <summary>清空某流的全部方向区间（连接关闭/重置时调用）。</summary>
    /// <param name="flowKey">流键。</param>
    public void Reset(FlowKey flowKey)
    {
        lock (_gate)
        {
            _intervals.Remove((flowKey, PacketDirection.Inbound));
            _intervals.Remove((flowKey, PacketDirection.Outbound));
            _intervals.Remove((flowKey, PacketDirection.Unknown));
        }
    }

    /// <summary>
    /// 清空某流及其反向键的全部方向区间（流表淘汰钩子调用；同一条流的包可能以任一观察方向作为流键登记）。
    /// </summary>
    /// <param name="flowKey">流键（任一方向）。</param>
    /// <returns>被移除的区间段总数。</returns>
    public int ResetFlow(FlowKey flowKey)
    {
        lock (_gate)
        {
            var removed = RemoveLocked(flowKey);
            var reverse = flowKey.Reverse();
            if (reverse != flowKey)
            {
                removed += RemoveLocked(reverse);
            }

            return removed;
        }
    }

    private int RemoveLocked(FlowKey flowKey)
    {
        var removed = 0;
        if (_intervals.Remove((flowKey, PacketDirection.Inbound), out var inbound))
        {
            removed += inbound.Count;
        }

        if (_intervals.Remove((flowKey, PacketDirection.Outbound), out var outbound))
        {
            removed += outbound.Count;
        }

        if (_intervals.Remove((flowKey, PacketDirection.Unknown), out var unknown))
        {
            removed += unknown.Count;
        }

        return removed;
    }

    /// <summary>清空全表。</summary>
    public void ResetAll()
    {
        lock (_gate)
        {
            _intervals.Clear();
        }
    }

    private static PacketDirection Opposite(PacketDirection direction) => direction switch
    {
        PacketDirection.Inbound => PacketDirection.Outbound,
        PacketDirection.Outbound => PacketDirection.Inbound,
        _ => PacketDirection.Unknown,
    };

    private static int CompareSeq(uint left, uint right) => unchecked((int)(left - right));

    private bool TryCompensateLocked(FlowKey flowKey, PacketDirection direction, uint seq, out uint compensated)
    {
        compensated = seq;
        if (!_intervals.TryGetValue((flowKey, direction), out var list) || list.Count == 0)
        {
            return true;
        }

        if (CompareSeq(seq, list[0].Start) < 0)
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < list.Count; i++)
        {
            if (CompareSeq(list[i].Start, seq) <= 0)
            {
                sum += list[i].Delta;
            }
        }

        compensated = unchecked(seq + (uint)sum);
        return true;
    }

    private int TotalLocked()
    {
        var total = 0;
        foreach (var list in _intervals.Values)
        {
            total += list.Count;
        }

        return total;
    }

    private void PruneLocked(DateTimeOffset at)
    {
        if (at == default)
        {
            return;
        }

        List<(FlowKey Flow, PacketDirection Direction)>? stale = null;
        foreach (var (key, list) in _intervals)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (at - list[i].At > Ttl)
                {
                    list.RemoveAt(i);
                }
            }

            if (list.Count == 0)
            {
                stale ??= [];
                stale.Add(key);
            }
        }

        if (stale is null)
        {
            return;
        }

        foreach (var key in stale)
        {
            _intervals.Remove(key);
        }
    }

    private readonly record struct Interval(uint Start, int Delta, DateTimeOffset At);
}
