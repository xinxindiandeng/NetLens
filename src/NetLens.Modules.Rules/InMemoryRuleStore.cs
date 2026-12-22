namespace NetLens.Modules.Rules;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>内存规则存储：线程安全字典 + 原子快照（优先级降序、名称升序、ID 升序）；写入前校验规则合法性。</summary>
public sealed class InMemoryRuleStore : IRuleStore
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, RuleDefinition> _rules = [];

    /// <inheritdoc />
    public IReadOnlyList<RuleDefinition> Snapshot()
    {
        lock (_gate)
        {
            return _rules.Values
                .OrderByDescending(static rule => rule.Priority)
                .ThenBy(static rule => rule.Name, StringComparer.Ordinal)
                .ThenBy(static rule => rule.Id)
                .ToArray();
        }
    }

    /// <inheritdoc />
    public ValueTask UpsertAsync(RuleDefinition rule, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ct.ThrowIfCancellationRequested();
        var errors = RuleValidator.Validate(rule);
        if (errors.Count > 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rule.invalid", string.Join("；", errors)));
        }

        lock (_gate)
        {
            _rules[rule.Id] = rule;
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask DeleteAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _rules.Remove(id);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ValidateAsync(RuleDefinition rule, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(RuleValidator.Validate(rule));
    }

    /// <inheritdoc />
    public ValueTask ReloadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
