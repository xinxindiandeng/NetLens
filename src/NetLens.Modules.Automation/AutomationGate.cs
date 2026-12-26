namespace NetLens.Modules.Automation;

using NetLens.Kernel.Contracts;

/// <summary>自动化互斥门（M21）：默认由内置规则持有；WebHook / 转发器接管前需取得所有权，切换需先释放旧所有者。</summary>
public sealed class AutomationGate : IAutomationGate
{
    private readonly object _sync = new();
    private AutomationDomain _owner = AutomationDomain.BuiltInRules;

    /// <inheritdoc />
    public AutomationDomain Owner
    {
        get
        {
            lock (_sync)
            {
                return _owner;
            }
        }
    }

    /// <inheritdoc />
    public bool Acquire(AutomationDomain domain, out string? error)
    {
        lock (_sync)
        {
            if (domain == AutomationDomain.BuiltInRules || _owner == domain)
            {
                _owner = domain;
                error = null;
                return true;
            }

            if (_owner != AutomationDomain.BuiltInRules)
            {
                error = $"当前由「{Label(_owner)}」接管，请先释放后再切换。";
                return false;
            }

            _owner = domain;
            error = null;
            return true;
        }
    }

    /// <inheritdoc />
    public bool Release(AutomationDomain domain)
    {
        lock (_sync)
        {
            if (_owner != domain)
            {
                return false;
            }

            _owner = AutomationDomain.BuiltInRules;
            return true;
        }
    }

    /// <summary>接管域中文名。</summary>
    /// <param name="domain">接管域。</param>
    public static string Label(AutomationDomain domain) => domain switch
    {
        AutomationDomain.WebHook => "WebHook",
        AutomationDomain.Forwarder => "转发器",
        _ => "内置规则",
    };
}
