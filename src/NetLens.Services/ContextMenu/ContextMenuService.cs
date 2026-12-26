namespace NetLens.Services.ContextMenu;

using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Menus;
using NetLens.Kernel.Primitives;

/// <summary>
/// 上下文菜单服务（§24.1）：校验目标 → 收集核心 provider（优先级 0–99，预算 <see cref="ContextMenuOptions.CoreBudgetMs"/>）
/// 与插件 provider（100+，预算 <see cref="ContextMenuOptions.PluginBudgetMs"/>，失败 / 超时只跳过并标降级）
/// → 按 CommandId 去重（核心优先）→ 排序（核心在前，按分组 / 顺序 / 文案）→ 裁剪（核心 ≤ 24、插件 ≤ 6、子菜单 ≤ 1 层）
/// → 禁用项强制带原因 → 产出唯一 <see cref="ContextMenuModel"/>。
/// 本服务不执行任何命令、不访问剪贴板或窗口，也不引用任何 UI 类型。
/// </summary>
public sealed class ContextMenuService
{
    private const string Category = "NetLens.Services.ContextMenu.ContextMenuService";

    private readonly IReadOnlyList<IContextMenuProvider> _providers;
    private readonly IReadOnlyList<ContextMenuCommandInfo> _commands = ContextMenuCommandCatalog.All;
    private readonly ContextMenuOptions _options;
    private readonly IReadOnlySet<string> _loadedModules;
    private readonly Func<IReadOnlySet<string>>? _loadedModulesAccessor;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造上下文菜单服务。</summary>
    /// <param name="providers">菜单项 provider 列表（核心与插件均可）。</param>
    /// <param name="options">预算与上限选项（可空，用默认值）。</param>
    /// <param name="loadedModules">已加载模块 Id 集合（可空；供 provider 判断知识 / AI / 改包能力）。</param>
    /// <param name="loadedModulesAccessor">动态读取已加载模块集合的委托（可空；懒加载场景优先于 <paramref name="loadedModules"/>）。</param>
    /// <param name="log">日志接收器（可空，缺省空日志）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public ContextMenuService(
        IEnumerable<IContextMenuProvider> providers,
        ContextMenuOptions? options = null,
        IReadOnlySet<string>? loadedModules = null,
        Func<IReadOnlySet<string>>? loadedModulesAccessor = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = [.. providers.Where(item => item is not null).OrderBy(item => item.Priority).ThenBy(item => item.Id, StringComparer.Ordinal)];
        _options = options ?? new ContextMenuOptions();
        _loadedModules = loadedModules ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _loadedModulesAccessor = loadedModulesAccessor;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>构造时注入的预算与上限选项。</summary>
    public ContextMenuOptions Options => _options;

    /// <summary>全部核心命令目录条目。</summary>
    public IReadOnlyList<ContextMenuCommandInfo> ListCommands() => _commands;

    /// <summary>按 CommandId 查命令目录。</summary>
    /// <param name="commandId">命令 Id。</param>
    /// <param name="info">取到的目录条目。</param>
    public bool TryGetCommand(string? commandId, out ContextMenuCommandInfo info)
    {
        if (!string.IsNullOrWhiteSpace(commandId))
        {
            var trimmed = commandId.Trim();
            foreach (var command in _commands)
            {
                if (string.Equals(command.CommandId, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    info = command;
                    return true;
                }
            }
        }

        info = null!;
        return false;
    }

    /// <summary>为目标与触发方式构建唯一菜单模型（不执行任何命令）。</summary>
    /// <param name="target">菜单目标。</param>
    /// <param name="trigger">触发方式。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<ContextMenuModel> BuildAsync(ContextMenuTarget target, ContextMenuTrigger trigger, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ValidateTarget(target);

        var attributes = target.Attributes;
        var ctx = new ContextMenuContext(
            target,
            trigger,
            _loadedModulesAccessor?.Invoke() ?? _loadedModules,
            AppName: Attr(attributes, "appName"),
            Protocol: Attr(attributes, "protocol"),
            IsHttpExchange: string.Equals(Attr(attributes, "isHttp"), "true", StringComparison.OrdinalIgnoreCase),
            DynamicPlugins: !string.Equals(Attr(attributes, "dynamicPlugins"), "false", StringComparison.OrdinalIgnoreCase));

        var warnings = new List<string>();
        var degraded = false;
        var contributed = new List<(ContextMenuItem Item, bool IsPlugin, string ProviderId)>();
        var coreWatch = Stopwatch.StartNew();
        var coreOverBudget = false;
        var coreBudget = TimeSpan.FromMilliseconds(Math.Max(0, _options.CoreBudgetMs));

        foreach (var provider in _providers.Where(item => item.Priority < 100))
        {
            ct.ThrowIfCancellationRequested();
            var remaining = coreBudget - coreWatch.Elapsed;
            var budget = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
            var (items, timedOut, error) = await ContributeAsync(provider, ctx, budget, ct).ConfigureAwait(false);
            if (timedOut)
            {
                coreOverBudget = true;
                warnings.Add($"核心菜单 provider {provider.Id} 超出预算 {_options.CoreBudgetMs} ms，已跳过。");
                continue;
            }

            if (error is not null)
            {
                warnings.Add($"核心菜单 provider {provider.Id} 异常，已跳过：{error.Message}");
                continue;
            }

            if (items is null)
            {
                continue;
            }

            foreach (var item in items)
            {
                contributed.Add((item, false, provider.Id));
            }
        }

        coreWatch.Stop();
        long pluginMs = 0;
        var pluginProviders = _providers.Where(item => item.Priority >= 100).ToList();
        if (pluginProviders.Count > 0)
        {
            if (!ctx.DynamicPlugins)
            {
                warnings.Add("当前宿主不支持动态插件，插件菜单项已跳过。");
            }
            else
            {
                var pluginWatch = Stopwatch.StartNew();
                var pluginBudget = TimeSpan.FromMilliseconds(Math.Max(1, _options.PluginBudgetMs));
                var results = await Task.WhenAll(pluginProviders.Select(provider => ContributeAsync(provider, ctx, pluginBudget, ct))).ConfigureAwait(false);
                pluginWatch.Stop();
                pluginMs = pluginWatch.ElapsedMilliseconds;
                for (var index = 0; index < pluginProviders.Count; index++)
                {
                    var provider = pluginProviders[index];
                    var (items, timedOut, error) = results[index];
                    if (timedOut)
                    {
                        degraded = true;
                        warnings.Add($"插件菜单 provider {provider.Id} 超出预算 {_options.PluginBudgetMs} ms，已跳过。");
                        LogPluginFailure(provider.Id, "timeout");
                        continue;
                    }

                    if (error is not null)
                    {
                        degraded = true;
                        warnings.Add($"插件菜单 provider {provider.Id} 异常，已跳过：{error.Message}");
                        LogPluginFailure(provider.Id, "exception");
                        continue;
                    }

                    if (items is null)
                    {
                        continue;
                    }

                    foreach (var item in items)
                    {
                        contributed.Add((item, true, provider.Id));
                    }
                }
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var coreItems = new List<ContextMenuItem>();
        var pluginItems = new List<ContextMenuItem>();
        foreach (var (raw, isPlugin, providerId) in contributed)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(raw.CommandId) || raw.State == ContextMenuItemState.Hidden)
            {
                continue;
            }

            if (isPlugin)
            {
                if (raw.Section != ContextMenuSection.Plugin)
                {
                    degraded = true;
                    warnings.Add($"插件 {providerId} 的菜单项 {raw.CommandId} 未落在 Plugin 分组，已丢弃。");
                    LogPluginFailure(providerId, "section");
                    continue;
                }

                if (!seen.Add(raw.CommandId))
                {
                    degraded = true;
                    warnings.Add($"插件菜单项 {raw.CommandId} 与既有命令冲突，已丢弃。");
                    LogPluginFailure(providerId, "conflict");
                    continue;
                }

                var owner = string.IsNullOrWhiteSpace(raw.Owner) || string.Equals(raw.Owner, ContextMenuOptions.CoreOwner, StringComparison.Ordinal)
                    ? providerId
                    : raw.Owner;
                pluginItems.Add(NormalizeItem(raw with { Owner = owner }));
                continue;
            }

            if (!seen.Add(raw.CommandId))
            {
                continue;
            }

            coreItems.Add(NormalizeItem(raw));
        }

        coreItems = [.. coreItems.OrderBy(item => (int)item.Section).ThenBy(item => item.Order).ThenBy(item => item.Label, StringComparer.Ordinal)];
        pluginItems = [.. pluginItems.OrderBy(item => item.Order).ThenBy(item => item.Label, StringComparer.Ordinal)];

        var truncated = 0;
        var coreCap = Math.Max(1, _options.MaxCoreItems);
        var pluginCap = Math.Max(1, _options.MaxPluginItems);
        if (coreItems.Count > coreCap)
        {
            truncated += coreItems.Count - coreCap;
            warnings.Add($"核心菜单项超过上限 {coreCap}，已截断 {coreItems.Count - coreCap} 项。");
            coreItems = [.. coreItems.Take(coreCap)];
        }

        if (pluginItems.Count > pluginCap)
        {
            truncated += pluginItems.Count - pluginCap;
            degraded = true;
            warnings.Add($"插件菜单项超过上限 {pluginCap}，已截断 {pluginItems.Count - pluginCap} 项。");
            pluginItems = [.. pluginItems.Take(pluginCap)];
        }

        var finalItems = new List<ContextMenuItem>(coreItems.Count + pluginItems.Count);
        finalItems.AddRange(coreItems);
        finalItems.AddRange(pluginItems);

        if (coreOverBudget || coreWatch.ElapsedMilliseconds > _options.CoreBudgetMs || pluginMs > _options.PluginBudgetMs)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Debug,
                Category,
                LogEvents.ContextMenuOverBudget,
                $"菜单构建超预算：核心 {coreWatch.ElapsedMilliseconds}ms / 插件 {pluginMs}ms，截断 {truncated} 项。"));
        }

        return new ContextMenuModel(target, trigger, finalItems, degraded, warnings);
    }

    private void LogPluginFailure(string providerId, string reason)
    {
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            Category,
            LogEvents.ContextMenuProviderFailed,
            $"插件菜单 provider {providerId} 失败/冲突（{reason}），已跳过并降级。"));
    }

    private ContextMenuItem NormalizeItem(ContextMenuItem item)
    {
        var maxChars = Math.Max(1, _options.MaxLabelChars);
        var label = string.IsNullOrWhiteSpace(item.Label) ? item.CommandId : item.Label.Trim();
        if (label.Length > maxChars)
        {
            label = label[..(maxChars - 1)] + "…";
        }

        var reason = item.DisabledReason;
        if (item.State is ContextMenuItemState.Disabled or ContextMenuItemState.CheckedDisabled && string.IsNullOrWhiteSpace(reason))
        {
            reason = "当前不可用（未说明原因）。";
        }

        IReadOnlyList<ContextMenuItem>? children = null;
        if (item.Children is { Count: > 0 } rawChildren && _options.MaxSubMenuDepth > 0)
        {
            var normalizedChildren = rawChildren
                .Where(child => child.State != ContextMenuItemState.Hidden)
                .Select(NormalizeItem)
                .ToList();
            children = normalizedChildren.Count > 0 ? normalizedChildren : null;
        }

        return item with { Label = label, DisabledReason = reason, Children = children };
    }

    private static async Task<(IReadOnlyList<ContextMenuItem>? Items, bool TimedOut, Exception? Error)> ContributeAsync(
        IContextMenuProvider provider,
        ContextMenuContext ctx,
        TimeSpan budget,
        CancellationToken ct)
    {
        ValueTask<IReadOnlyList<ContextMenuItem>> pending;
        try
        {
            pending = provider.ContributeAsync(ctx, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, false, ex);
        }

        if (pending.IsCompleted)
        {
            try
            {
                return (pending.Result, false, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (null, false, ex);
            }
        }

        var task = pending.AsTask();
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delay = Task.Delay(budget, delayCts.Token);
        var winner = await Task.WhenAny(task, delay).ConfigureAwait(false);
        delayCts.Cancel();
        if (winner != task)
        {
            ct.ThrowIfCancellationRequested();
            return (null, true, null);
        }

        try
        {
            return (await task.ConfigureAwait(false), false, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, false, ex);
        }
    }

    private static void ValidateTarget(ContextMenuTarget target)
    {
        var valid = target.Kind switch
        {
            ContextMenuTargetKind.PacketRow or ContextMenuTargetKind.ProtocolField => target.PacketId is > 0,
            ContextMenuTargetKind.PacketPayloadSelection => target.PacketId is > 0 && target.Selection is { Length: >= 1 },
            ContextMenuTargetKind.ExchangeRow => target.ExchangeId is > 0,
            ContextMenuTargetKind.FlowItem => target.FlowId is > 0,
            ContextMenuTargetKind.AppChip => !string.IsNullOrWhiteSpace(target.AppId),
            ContextMenuTargetKind.SessionItem or ContextMenuTargetKind.RuleItem or ContextMenuTargetKind.PluginItem => true,
            _ => false,
        };
        if (!valid)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ctx.invalid_target", "上下文菜单目标缺少必要标识，或字节选区无效。"));
        }
    }

    private static string? Attr(IReadOnlyDictionary<string, string>? attributes, string key) =>
        attributes is not null && attributes.TryGetValue(key, out var value) ? value : null;
}
