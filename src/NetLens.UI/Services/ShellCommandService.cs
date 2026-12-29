namespace NetLens.UI.Services;

using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// 外壳命令服务（MVVM §30.1 / §30.9）：把「窗口级后台动作」从视图搬到服务层——
/// 异常兜底、剪贴板 / 文件选择 / 导出、应用选择器、追踪流与改包窗口、主题与强调色切换。
/// 视图模型只经本服务执行动作，不再直接碰 <see cref="UiServices"/> 里的细节；视图只订阅状态变化。
/// </summary>
internal sealed class ShellCommandService(
    ShellViewModel shell,
    UiServices ui,
    IAppPickerDialogService appPicker,
    IShellWindowService windows)
{
    /// <summary>外观或强调色已切换（视图收到后重建主窗口以刷新手写控件）。</summary>
    public event EventHandler? AppearanceChanged;

    /// <summary>窗口级异常兜底：按当前页写回该页视图模型状态文本并统一呈现（§30.3 <see cref="IUiErrorPresenter"/>），不弹未处理异常。</summary>
    /// <param name="action">要执行的动作。</param>
    public async Task RunSafeAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            switch (shell.Page)
            {
                case ShellPage.Nic or ShellPage.App or ShellPage.Config:
                    shell.Capture.ReportUnexpected(ex);
                    break;
                case ShellPage.Toolbox:
                    shell.Toolbox.ReportUnexpected(ex);
                    break;
                case ShellPage.Web or ShellPage.Diag or ShellPage.Sessions or ShellPage.Panels:
                    shell.Library.ReportUnexpected(ex);
                    break;
                default:
                    break;
            }

            ui.Errors.PresentFatal(ex);
        }
    }

    /// <summary>复制文本到剪贴板（失败提示而不静默，§30.7）。</summary>
    /// <param name="text">待复制文本。</param>
    public async Task<bool> CopyAsync(string text)
    {
        if (await ui.Clipboard.SetTextAsync(text).ConfigureAwait(true))
        {
            return true;
        }

        ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "复制失败：剪贴板不可用");
        return false;
    }

    /// <summary>把字节保存成 .bin（详情坞字节视图「导出 .bin」用）；取消返回 <c>null</c>。</summary>
    /// <param name="bytes">字节。</param>
    public async Task<string?> SaveBytesAsync(byte[] bytes)
    {
        var path = await ui.Files.PickSaveAsync(new UiFilePickerOptions("导出字节（.bin）", ["*.bin"])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        await File.WriteAllBytesAsync(path, bytes).ConfigureAwait(true);
        return path;
    }

    /// <summary>把指定包载荷按格式导出为文本 / 原始字节文件（详情坞「导出包载荷」用）；取消或失败返回 <c>null</c>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="format">载荷导出格式。</param>
    public async Task<string?> ExportPacketPayloadAsync(long packetId, PayloadExportFormat format)
    {
        var (extension, title) = format switch
        {
            PayloadExportFormat.Hex => (".hex", "导出载荷（Hex 文本）"),
            PayloadExportFormat.Base64 => (".b64", "导出载荷（Base64）"),
            PayloadExportFormat.Raw => (".bin", "导出载荷（原始字节）"),
            _ => (".txt", "导出载荷（文本）"),
        };
        var path = await ui.Files.PickSaveAsync(new UiFilePickerOptions(title, ["*" + extension])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        return await shell.Library.ExportPacketPayloadAsync(packetId, path, format).ConfigureAwait(true) ? path : null;
    }

    /// <summary>导出当前会话：实时 / 应用通道先把抓包会话载入会话库再导出；无会话时跳到会话管理。</summary>
    public async Task ExportCurrentAsync()
    {
        if (shell.Page is ShellPage.Nic or ShellPage.App && shell.Capture.SessionId is { } id)
        {
            if (shell.Library.CurrentSessionId != id)
            {
                await shell.Library.RefreshAsync().ConfigureAwait(true);
                await shell.Library.OpenSessionAsync(id).ConfigureAwait(true);
            }
        }

        if (shell.Library.CurrentSessionId is null)
        {
            ui.Navigation.Navigate(ShellPage.Sessions);
            return;
        }

        await shell.Library.ExportAsync().ConfigureAwait(true);
    }

    /// <summary>清空包表：抓包中清空会丢掉表格已采集的行（会话库不受影响），只在不可恢复时确认（§30.3 <see cref="IDialogService"/>）。</summary>
    public async Task ClearPacketsAsync()
    {
        if (shell.Capture.IsCapturing
            && !await ui.Dialogs.ConfirmAsync(
                "清空包表",
                "抓包进行中：表格里已采集的行清空后不会自动恢复（会话库中的包不受影响）。继续吗？",
                ui.Localization["action.confirm"],
                ui.Localization["action.cancel"]).ConfigureAwait(true))
        {
            return;
        }

        shell.Capture.ClearPackets();
    }

    /// <summary>打开应用选择器对话框（组合根单例视图模型；取消返回 <c>null</c>，确认返回生成的选择）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<AppCaptureSelection?> PickAppsAsync(CancellationToken ct = default) => appPicker.PickAsync(ct);

    /// <summary>启动前选择应用：确认后切到按应用模式并保存完整待启动范围，供「开始抓包」直接使用。</summary>
    public async Task PickStartupAppsAsync()
    {
        var selection = await PickAppsAsync(CancellationToken.None).ConfigureAwait(true);
        if (selection is null)
        {
            return;
        }

        // 应用选择器属「应用抓包」页：切页后未抓包时模式设为「应用」，再保存待启动范围。
        ui.Navigation.Navigate(ShellPage.App);
        shell.Capture.SelectedMode = "应用";
        shell.Capture.ApplyAppSelection(selection);
    }

    /// <summary>刷新当前页数据（F5 / 工具栏刷新）：按当前页分派到对应视图模型。</summary>
    public async Task RefreshCurrentAsync()
    {
        if (shell.Page == ShellPage.WeChat)
        {
            await shell.WeChat.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (shell.Page == ShellPage.Diag)
        {
            if (shell.AttributionDiagnostics is { } diagnostics)
            {
                await diagnostics.RefreshAsync().ConfigureAwait(true);
            }

            await shell.Library.RefreshAsync().ConfigureAwait(true);
            return;
        }

        if (shell.Page is ShellPage.Web or ShellPage.Sessions or ShellPage.Panels)
        {
            await shell.Library.RefreshAsync().ConfigureAwait(true);
            return;
        }

        await shell.Capture.LoadAsync().ConfigureAwait(true);
    }

    /// <summary>主题三态循环（跟随系统 → 亮色 → 暗色 → 跟随系统），应用后发出 <see cref="AppearanceChanged"/>。</summary>
    public async Task CycleThemeAsync()
    {
        var next = ui.Theme.Appearance switch
        {
            UiAppearance.System => UiAppearance.Light,
            UiAppearance.Light => UiAppearance.Dark,
            _ => UiAppearance.System,
        };
        await ui.Theme.ApplyAsync(next, ui.Theme.Motion).ConfigureAwait(true);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>切换强调色预设并落盘，随后发出 <see cref="AppearanceChanged"/>（与当前一致时不重复触发）。</summary>
    /// <param name="id">预设 id（空串 = 平台默认）。</param>
    public void SetAccent(string id)
    {
        var normalized = UiTheme.AccentPresets.Any(preset => string.Equals(preset.Id, id, StringComparison.Ordinal)) ? id : string.Empty;
        if (string.Equals(normalized, UiTheme.AccentId, StringComparison.Ordinal))
        {
            return;
        }

        UiTheme.SetAccent(normalized);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>选择归属诊断包导出路径（默认 JSON；取消返回 <c>null</c>）。</summary>
    public async Task<string?> PickDiagnosticsPathAsync()
    {
        var path = await ui.Files.PickSaveAsync(new UiFilePickerOptions("导出诊断包（.json）", ["*.json"])).ConfigureAwait(true);
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    /// <summary>按会话打开追踪流窗口（工具栏 / 右键菜单 / 快捷键共用）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    public void OpenFollow(long sessionId) => windows.OpenFollow(sessionId);

    /// <summary>打开改包 / 封包 / 回抓验证对话框（F129：工具栏与包 / 请求行右键菜单共用）。</summary>
    /// <param name="packetId">源包 ID。</param>
    /// <param name="sequence">源包序号（标题展示）。</param>
    /// <param name="sessionId">源包所属会话 ID（可空）。</param>
    /// <param name="flow">五元组文本（可空）。</param>
    public void OpenModify(long packetId, long sequence, long? sessionId, string? flow) =>
        windows.OpenModify(packetId, sequence, sessionId, flow);

    /// <summary>打开面板工作台并定位到指定面板（功能坞「在面板工作台中打开」）。</summary>
    /// <param name="id">面板 id。</param>
    public void OpenPanelInWorkbench(string id)
    {
        if (shell.Panels.Find(id) is null)
        {
            return;
        }

        shell.Panels.ActivePanelId = id;
        ui.Navigation.Navigate(ShellPage.Panels);
    }

    /// <summary>打开归属诊断页（目标条「归属诊断」）：已在该页则直接刷新诊断。</summary>
    public void OpenAttributionDiagnostics()
    {
        if (shell.Page == ShellPage.Diag)
        {
            if (shell.AttributionDiagnostics is { } same)
            {
                _ = RunSafeAsync(() => same.RefreshAsync());
            }

            return;
        }

        ui.Navigation.Navigate(ShellPage.Diag);
    }
}
