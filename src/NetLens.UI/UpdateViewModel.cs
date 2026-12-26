namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Services.Update;

/// <summary>更新面板热插拔组件行。</summary>
/// <param name="ComponentId">组件 Id。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Version">版本。</param>
/// <param name="State">运行态。</param>
/// <param name="HotSwap">热插拔模式。</param>
/// <param name="Note">阻塞原因（无则为空）。</param>
public sealed record UpdateComponentRow(
    string ComponentId,
    string DisplayName,
    string Version,
    string State,
    string HotSwap,
    string Note);

/// <summary>
/// 更新面板视图模型（UI 规范 §26.4.18）：读取当前版本 / 渠道 / 状态、切换渠道、检查更新（版本源未接入时如实显示不可用）、
/// 生成更新计划（干跑）、回滚最近回滚点与热插拔组件列表；不伪造成功、不自动下载或应用。
/// </summary>
public sealed class UpdateViewModel : ObservableObject
{
    private readonly UpdateService? _update;
    private readonly HotSwapService? _hotSwap;

    private string _currentVersionText = "—";
    private string _channelText = "Stable";
    private string _statusText;
    private string _summary;
    private string _planText = "点击「生成计划」按当前设置生成更新计划（干跑，不下载、不应用）。";
    private string _hotSwapText = "点击「刷新热插拔」查看可热插拔组件与运行态。";

    /// <summary>构造更新视图模型。</summary>
    /// <param name="update">更新服务（可空表示宿主未装配）。</param>
    /// <param name="hotSwap">热插拔服务（可空表示宿主未装配）。</param>
    public UpdateViewModel(UpdateService? update, HotSwapService? hotSwap)
    {
        _update = update;
        _hotSwap = hotSwap;
        _statusText = update is null ? "更新服务未装配（宿主未注册 UpdateService）" : "更新服务就绪";
        _summary = "点击「刷新」读取当前版本、渠道与状态。";
    }

    /// <summary>可热插拔组件列表。</summary>
    public ObservableCollection<UpdateComponentRow> Components { get; } = [];

    /// <summary>当前版本文本。</summary>
    public string CurrentVersionText
    {
        get => _currentVersionText;
        private set => SetProperty(ref _currentVersionText, value);
    }

    /// <summary>当前渠道（Stable / Beta / Nightly）。</summary>
    public string ChannelText
    {
        get => _channelText;
        private set => SetProperty(ref _channelText, value);
    }

    /// <summary>状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>状态 / 检查结果摘要。</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>更新计划摘要（干跑）。</summary>
    public string PlanText
    {
        get => _planText;
        private set => SetProperty(ref _planText, value);
    }

    /// <summary>热插拔列表摘要。</summary>
    public string HotSwapText
    {
        get => _hotSwapText;
        private set => SetProperty(ref _hotSwapText, value);
    }

    /// <summary>读取当前版本、渠道、状态并刷新热插拔列表。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (_update is null)
        {
            StatusText = "失败：更新服务未装配。";
            return;
        }

        try
        {
            var state = await _update.GetStateAsync(ct).ConfigureAwait(true);
            var settings = await _update.GetSettingsAsync(ct).ConfigureAwait(true);
            CurrentVersionText = state.CurrentVersion.ToString();
            ChannelText = settings.Channel.ToString();
            var pending = string.IsNullOrWhiteSpace(state.PendingVersion) ? "无" : state.PendingVersion;
            var checkedAt = state.LastCheckedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "从未";
            Summary = $"当前版本 {CurrentVersionText} · 渠道 {ChannelText} · 待生效 {pending} · 阶段 {state.Stage} · 上次检查 {checkedAt} · 历史记录 {state.History.Count} 条";
            StatusText = "已读取更新状态";
            await RefreshHotSwapAsync(ct).ConfigureAwait(true);
            StatusText = "已读取更新状态";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取更新状态：{ex.Message}";
        }
    }

    /// <summary>切换发布渠道并保存设置。</summary>
    /// <param name="channel">Stable / Beta / Nightly。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SetChannelAsync(string channel, CancellationToken ct = default)
    {
        if (_update is null)
        {
            StatusText = "失败：更新服务未装配。";
            return;
        }

        if (!Enum.TryParse<ReleaseChannel>(channel, ignoreCase: true, out var parsed))
        {
            StatusText = $"失败：未知渠道 {channel}（可选 Stable / Beta / Nightly）。";
            return;
        }

        try
        {
            var settings = await _update.GetSettingsAsync(ct).ConfigureAwait(true);
            await _update.SaveSettingsAsync(settings with { Channel = parsed }, ct).ConfigureAwait(true);
            ChannelText = parsed.ToString();
            StatusText = $"渠道已切换为 {ChannelText}（下次检查生效）";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：保存渠道：{ex.Message}";
        }
    }

    /// <summary>检查更新（跳过缓存；版本源不可用 / 限流时如实显示）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        if (_update is null)
        {
            StatusText = "失败：更新服务未装配。";
            return;
        }

        StatusText = "正在检查更新…";
        try
        {
            var result = await _update.CheckAsync(force: true, ct).ConfigureAwait(true);
            var latest = result.Latest is null ? "无" : result.Latest.Version.ToString();
            var flags = new List<string>();
            if (result.IsCached)
            {
                flags.Add("缓存");
            }

            if (result.RateLimited)
            {
                flags.Add("限流");
            }

            if (result.IsUpdateAvailable)
            {
                flags.Add("有新版本");
            }

            var checkedAt = result.CheckedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            Summary = $"检查结果：当前 {CurrentVersionText} · 最新 {latest} · 来源 {result.Source} · 检查时间 {checkedAt} · {(flags.Count == 0 ? "无可用更新" : string.Join(" / ", flags))}";
            StatusText = result.Latest is null
                ? "检查完成：版本源不可用（详见摘要；当前版本源未接入）"
                : (result.IsUpdateAvailable ? $"发现新版本 {latest}" : "已是最新版本");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：检查更新：{ex.Message}";
        }
    }

    /// <summary>生成更新计划（干跑，不下载、不应用）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task PlanAsync(CancellationToken ct = default)
    {
        if (_update is null)
        {
            StatusText = "失败：更新服务未装配。";
            PlanText = "失败：更新服务未装配。";
            return;
        }

        StatusText = "正在生成更新计划…";
        try
        {
            var plan = await _update.PlanAsync(new UpdatePlanRequest(null), ct).ConfigureAwait(true);
            var blockers = plan.Blockers.Count == 0
                ? "无"
                : string.Join("；", plan.Blockers.Select(static blocker => $"{blocker.Code}（{blocker.Message}）"));
            var warnings = plan.Warnings.Count == 0 ? "无" : string.Join("；", plan.Warnings);
            PlanText = $"计划 {plan.PlanId} · 目标 {plan.TargetVersion} · 模式 {plan.Mode} · 组件 {plan.Components.Count} · 下载 {plan.DownloadBytes} B · 需要重启={(plan.RequiresRestart ? "是" : "否")} · 可热插拔={(plan.CanHotSwap ? "是" : "否")}\n阻塞项：{blockers}\n警告：{warnings}";
            StatusText = plan.IsBlocked ? "计划存在阻塞项（未应用）" : "计划已生成（干跑，未下载 / 未应用）";
        }
        catch (NetLensException ex)
        {
            PlanText = $"失败：{ex.Error.Message}";
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            PlanText = $"失败：生成计划异常：{ex.Message}";
            StatusText = $"失败：生成计划：{ex.Message}";
        }
    }

    /// <summary>回滚到最近回滚点（无回滚点时如实显示原因）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RollbackAsync(CancellationToken ct = default)
    {
        if (_update is null)
        {
            StatusText = "失败：更新服务未装配。";
            return;
        }

        try
        {
            var result = await _update.RollbackAsync(null, null, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = $"失败：{result.Error?.Message ?? "未找到可用的回滚点。"}";
                return;
            }

            StatusText = "已回滚到最近回滚点";
            await LoadAsync(ct).ConfigureAwait(true);
            StatusText = "已回滚到最近回滚点";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：回滚：{ex.Message}";
        }
    }

    /// <summary>刷新热插拔组件列表。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshHotSwapAsync(CancellationToken ct = default)
    {
        if (_hotSwap is null)
        {
            HotSwapText = "热插拔服务未装配（宿主未注册 HotSwapService）。";
            return;
        }

        try
        {
            var components = await _hotSwap.ListComponentsAsync(ct).ConfigureAwait(true);
            Components.Clear();
            foreach (var component in components)
            {
                Components.Add(new UpdateComponentRow(
                    component.ComponentId,
                    component.DisplayName,
                    component.Version,
                    component.State.ToString(),
                    component.HotSwap.ToString(),
                    component.BlockedReason ?? string.Empty));
            }

            HotSwapText = components.Count == 0
                ? "暂无可热插拔组件（当前模块骨架未登记组件宿主）。"
                : $"共 {components.Count} 个组件";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            HotSwapText = $"失败：{ex.Message}";
            StatusText = $"失败：刷新热插拔：{ex.Message}";
        }
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";
}
