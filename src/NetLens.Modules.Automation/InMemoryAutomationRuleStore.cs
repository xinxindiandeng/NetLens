namespace NetLens.Modules.Automation;

using NetLens.Kernel.Contracts;

/// <summary>自动化规则存储（M21，内存实现）：WebHook 与转发器各自一组规则，支持新增 / 更新 / 删除 / 排序 / 批量启停 / 恢复默认。</summary>
public sealed class InMemoryAutomationRuleStore : IAutomationRuleStore
{
    private readonly object _sync = new();
    private readonly Dictionary<AutomationDomain, List<AutomationRule>> _rules = new()
    {
        [AutomationDomain.WebHook] = [],
        [AutomationDomain.Forwarder] = [],
    };

    /// <summary>构造规则存储并载入两个域的默认规则。</summary>
    public InMemoryAutomationRuleStore()
    {
        RestoreDefaults(AutomationDomain.WebHook);
        RestoreDefaults(AutomationDomain.Forwarder);
    }

    /// <inheritdoc />
    public IReadOnlyList<AutomationRule> Snapshot(AutomationDomain domain)
    {
        lock (_sync)
        {
            return [.. List(domain).OrderBy(rule => rule.Order)];
        }
    }

    /// <inheritdoc />
    public AutomationRule Add(AutomationDomain domain, string? name, string? match)
    {
        lock (_sync)
        {
            var list = List(domain);
            var order = list.Count == 0 ? 1 : list.Max(rule => rule.Order) + 1;
            var rule = new AutomationRule(
                Guid.NewGuid(),
                string.IsNullOrWhiteSpace(name) ? "未命名规则" : name.Trim(),
                string.IsNullOrWhiteSpace(match) ? "http" : match.Trim(),
                Enabled: true,
                order);
            list.Add(rule);
            return rule;
        }
    }

    /// <inheritdoc />
    public bool Update(AutomationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        lock (_sync)
        {
            foreach (var list in _rules.Values)
            {
                var index = list.FindIndex(item => item.Id == rule.Id);
                if (index < 0)
                {
                    continue;
                }

                var existing = list[index];
                list[index] = rule with
                {
                    Name = string.IsNullOrWhiteSpace(rule.Name) ? "未命名规则" : rule.Name.Trim(),
                    Match = string.IsNullOrWhiteSpace(rule.Match) ? "http" : rule.Match.Trim(),
                    Order = existing.Order,
                };
                return true;
            }

            return false;
        }
    }

    /// <inheritdoc />
    public bool Remove(Guid id)
    {
        lock (_sync)
        {
            foreach (var list in _rules.Values)
            {
                var index = list.FindIndex(item => item.Id == id);
                if (index < 0)
                {
                    continue;
                }

                list.RemoveAt(index);
                Renumber(list);
                return true;
            }

            return false;
        }
    }

    /// <inheritdoc />
    public bool Move(Guid id, int delta)
    {
        if (delta == 0)
        {
            return false;
        }

        lock (_sync)
        {
            foreach (var domain in _rules.Keys.ToList())
            {
                var ordered = _rules[domain].OrderBy(rule => rule.Order).ToList();
                var index = ordered.FindIndex(item => item.Id == id);
                if (index < 0)
                {
                    continue;
                }

                var target = index + Math.Sign(delta);
                if (target < 0 || target >= ordered.Count)
                {
                    return false;
                }

                (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
                for (var i = 0; i < ordered.Count; i++)
                {
                    ordered[i] = ordered[i] with { Order = i + 1 };
                }

                _rules[domain] = ordered;
                return true;
            }

            return false;
        }
    }

    /// <inheritdoc />
    public int SetEnabled(IEnumerable<Guid> ids, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var set = ids.ToHashSet();
        if (set.Count == 0)
        {
            return 0;
        }

        var changed = 0;
        lock (_sync)
        {
            foreach (var list in _rules.Values)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (set.Contains(list[i].Id) && list[i].Enabled != enabled)
                    {
                        list[i] = list[i] with { Enabled = enabled };
                        changed++;
                    }
                }
            }
        }

        return changed;
    }

    /// <inheritdoc />
    public int RemoveMany(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var set = ids.ToHashSet();
        if (set.Count == 0)
        {
            return 0;
        }

        var removed = 0;
        lock (_sync)
        {
            foreach (var list in _rules.Values)
            {
                removed += list.RemoveAll(rule => set.Contains(rule.Id));
                Renumber(list);
            }
        }

        return removed;
    }

    /// <inheritdoc />
    public void RestoreDefaults(AutomationDomain domain)
    {
        lock (_sync)
        {
            _rules[domain] = domain switch
            {
                AutomationDomain.WebHook =>
                [
                    new AutomationRule(Guid.NewGuid(), "响应 5xx 回调", "http.response.code >= 500", Enabled: true, Order: 1),
                    new AutomationRule(Guid.NewGuid(), "新建连接回调", "tcp.flags.syn == 1", Enabled: false, Order: 2),
                ],
                AutomationDomain.Forwarder =>
                [
                    new AutomationRule(Guid.NewGuid(), "全部 HTTP 事务", "http", Enabled: true, Order: 1),
                    new AutomationRule(Guid.NewGuid(), "DNS 查询汇总", "dns", Enabled: false, Order: 2),
                ],
                _ => [],
            };
        }
    }

    private List<AutomationRule> List(AutomationDomain domain)
    {
        if (!_rules.TryGetValue(domain, out var list))
        {
            list = [];
            _rules[domain] = list;
        }

        return list;
    }

    private static void Renumber(List<AutomationRule> list)
    {
        list.Sort((left, right) => left.Order.CompareTo(right.Order));
        for (var i = 0; i < list.Count; i++)
        {
            list[i] = list[i] with { Order = i + 1 };
        }
    }
}
