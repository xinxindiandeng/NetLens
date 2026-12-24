namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 协议修复器注册表（主文档 §13.4.2）：按 <see cref="IProtocolRepairer.Order"/> 升序（内层 → 外层）链式执行，
/// 单修复器异常只产生一条 Error 级 <c>MOD.REPAIRER_FAILED</c> 问题而不抛出；出现 Error/Blocker 即终止链。
/// </summary>
public sealed class ProtocolRepairerRegistry
{
    private readonly List<Entry> _entries = [];
    private readonly Lock _gate = new();

    /// <summary>最多重跑轮数（修复器改长后让外层重算；默认 4）。</summary>
    public int MaxRepairPasses { get; set; } = 4;

    /// <summary>按 Order 升序（同 Order 按 ID）排列的当前修复器。</summary>
    public IReadOnlyList<IProtocolRepairer> Repairers
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries
                    .OrderBy(entry => entry.Repairer.Order)
                    .ThenBy(entry => entry.Repairer.Id, StringComparer.Ordinal)
                    .Select(entry => entry.Repairer)];
            }
        }
    }

    /// <summary>注册修复器（同 ID 覆盖）。</summary>
    /// <param name="repairer">修复器。</param>
    /// <param name="owner">注册方标识（插件卸载时按 owner 校验；可空）。</param>
    public void Register(IProtocolRepairer repairer, string? owner = null)
    {
        ArgumentNullException.ThrowIfNull(repairer);
        lock (_gate)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (string.Equals(_entries[i].Repairer.Id, repairer.Id, StringComparison.Ordinal))
                {
                    _entries[i] = new Entry(repairer, owner);
                    return;
                }
            }

            _entries.Add(new Entry(repairer, owner));
        }
    }

    /// <summary>按 ID 注销修复器。</summary>
    /// <param name="id">修复器 ID。</param>
    /// <param name="owner">若提供则要求注册方一致。</param>
    /// <returns>是否移除。</returns>
    public bool Unregister(string id, string? owner = null)
    {
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }

        lock (_gate)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                if (!string.Equals(_entries[i].Repairer.Id, id, StringComparison.Ordinal))
                {
                    continue;
                }

                if (owner is not null && !string.Equals(_entries[i].Owner, owner, StringComparison.Ordinal))
                {
                    return false;
                }

                _entries.RemoveAt(i);
                return true;
            }

            return false;
        }
    }

    /// <summary>执行修复链。</summary>
    /// <param name="ctx">修复上下文（原始帧/当前帧/开关）。</param>
    /// <param name="existing">既有问题（校验阶段产出；会合并进返回结果）。</param>
    /// <returns>修复后的帧、合并后的问题与已应用修复器 ID。</returns>
    public RepairResult Run(in RepairContext ctx, IReadOnlyList<ModificationIssue>? existing = null)
    {
        var issues = new List<ModificationIssue>();
        if (existing is { Count: > 0 })
        {
            issues.AddRange(existing);
        }

        var applied = new List<string>();
        var original = ctx.OriginalFrame.ToArray();
        var frame = ctx.MutableFrame.ToArray();
        var repairers = Repairers;
        var passes = Math.Max(1, MaxRepairPasses);

        for (var pass = 0; pass < passes; pass++)
        {
            var changed = false;
            var stop = false;
            foreach (var repairer in repairers)
            {
                var current = new RepairContext(
                    original,
                    frame,
                    ctx.ChangedRanges,
                    ctx.Options,
                    ctx.TopProtocol,
                    ctx.FlowKey,
                    ctx.Direction,
                    ctx.At);
                bool can;
                try
                {
                    can = repairer.CanRepair(in current);
                }
                catch (Exception ex)
                {
                    issues.Add(Failed(repairer.Id, ex));
                    stop = true;
                    break;
                }

                if (!can)
                {
                    continue;
                }

                RepairResult? result;
                try
                {
                    result = repairer.Repair(in current);
                }
                catch (Exception ex)
                {
                    issues.Add(Failed(repairer.Id, ex));
                    stop = true;
                    break;
                }

                if (result is null)
                {
                    issues.Add(Failed(repairer.Id, new InvalidOperationException("repairer returned null")));
                    stop = true;
                    break;
                }

                if (result.Frame is { Length: > 0 } next && !next.AsSpan().SequenceEqual(frame))
                {
                    frame = next;
                    changed = true;
                }

                if (result.Issues is { Count: > 0 })
                {
                    foreach (var issue in result.Issues)
                    {
                        var tagged = issue.RepairerId is null ? issue with { RepairerId = repairer.Id } : issue;
                        issues.Add(tagged);
                        if (tagged.Severity is ModificationIssueSeverity.Error or ModificationIssueSeverity.Blocker)
                        {
                            stop = true;
                        }
                    }
                }

                if (result.Applied is { Count: > 0 })
                {
                    foreach (var id in result.Applied)
                    {
                        if (!applied.Contains(id, StringComparer.Ordinal))
                        {
                            applied.Add(id);
                        }
                    }
                }

                if (stop)
                {
                    break;
                }
            }

            if (stop || !changed)
            {
                break;
            }
        }

        return new RepairResult(frame, issues, applied);
    }

    /// <summary>创建内置修复器链（TLS → HTTP/1 → HTTP/2 → TCP → UDP → IPv4 → IPv6）。</summary>
    /// <param name="sequences">TCP 序号补偿表（可空；默认新建）。</param>
    public static ProtocolRepairerRegistry CreateDefault(SequenceAdjustmentTable? sequences = null)
    {
        sequences ??= new SequenceAdjustmentTable();
        var registry = new ProtocolRepairerRegistry();
        registry.Register(new TlsRecordRepairer(), "builtin");
        registry.Register(new Http1Repairer(), "builtin");
        registry.Register(new Http2Repairer(), "builtin");
        registry.Register(new TcpRepairer(sequences), "builtin");
        registry.Register(new UdpRepairer(), "builtin");
        registry.Register(new Ipv4Repairer(), "builtin");
        registry.Register(new Ipv6Repairer(), "builtin");
        return registry;
    }

    private static ModificationIssue Failed(string repairerId, Exception ex) =>
        new(
            ModificationIssueSeverity.Error,
            "MOD.REPAIRER_FAILED",
            $"Repairer {repairerId} failed: {ex.Message}",
            RepairerId: repairerId);

    private readonly record struct Entry(IProtocolRepairer Repairer, string? Owner);
}
