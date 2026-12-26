namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;

/// <summary>
/// 插件中心视图模型（M15 / UI 规范 v2.3 插件中心）：插件列表（形态 / 状态 / 能力 / 失败次数 / 最近错误 / 已授予权限）、
/// 发现、加载 / 卸载 / 重载 / 启停与权限授予；全部经 <see cref="ManagePluginsUseCase"/>，不直接触碰插件加载器。
/// 权限默认全拒绝，界面逐项展示含义；未接入插件服务时状态行如实说明。
/// </summary>
public sealed class PluginCenterViewModel : ObservableObject
{
    /// <summary>11 项权限的界面名称与说明（顺序与 <see cref="PluginPermissionsDto"/> 一致）。</summary>
    public static readonly IReadOnlyList<(string Name, string Label)> PermissionOptions =
    [
        ("ReadPackets", "读取封包"),
        ("ReadDecryptedPayload", "读取解密载荷"),
        ("WritePacketFormats", "写入/导出包格式"),
        ("WriteNotes", "写入备注"),
        ("ProposeModification", "提交改包草案"),
        ("RegisterAnalyzer", "注册分析器"),
        ("RegisterFilterField", "注册过滤字段"),
        ("RegisterKnowledge", "注册知识包"),
        ("RegisterUiPanel", "注册界面面板"),
        ("NetworkAccess", "网络访问"),
        ("FileSandbox", "沙箱文件访问"),
    ];

    private readonly ManagePluginsUseCase? _useCase;
    private PluginInfoDto? _selected;
    private string _statusText;
    private bool _busy;

    /// <summary>构造插件中心视图模型。</summary>
    /// <param name="useCase">插件管理用例（未接入为 <c>null</c>，界面显示不可用原因）。</param>
    public PluginCenterViewModel(ManagePluginsUseCase? useCase)
    {
        _useCase = useCase;
        _statusText = useCase is null
            ? "插件服务未接入：当前宿主没有 ManagePluginsUseCase。"
            : "尚未发现插件：点「重新发现」扫描插件目录。";
    }

    /// <summary>插件列表（发现 / 刷新后更新）。</summary>
    public ObservableCollection<PluginInfoDto> Plugins { get; } = [];

    /// <summary>当前选中的插件。</summary>
    public PluginInfoDto? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SelectedTitle));
                OnPropertyChanged(nameof(SelectedDetail));
                OnPropertyChanged(nameof(ToggleEnabledLabel));
            }
        }
    }

    /// <summary>是否已选中插件。</summary>
    public bool HasSelection => _selected is not null;

    /// <summary>选中插件标题行。</summary>
    public string SelectedTitle => _selected is null ? "未选择插件" : $"{_selected.Name}（{_selected.Id}）";

    /// <summary>选中插件摘要（版本 / 形态 / 状态 / 能力 / 失败次数 / 最近错误 / 已授予权限）。</summary>
    public string SelectedDetail
    {
        get
        {
            if (_selected is null)
            {
                return "在左侧选择一个插件查看详情。";
            }

            var capabilities = _selected.Capabilities.Count == 0
                ? "（无声明能力）"
                : string.Join(", ", _selected.Capabilities);
            var lastError = string.IsNullOrWhiteSpace(_selected.LastError) ? "无" : _selected.LastError;
            return string.Join(
                '\n',
                $"版本：{_selected.Version}",
                $"形态：{KindLabel(_selected.Kind)}",
                $"状态：{StateLabel(_selected.State)}",
                $"声明能力：{capabilities}",
                $"连续失败：{_selected.FailureCount}",
                $"最近错误：{lastError}",
                $"已授予权限：{PermissionsSummary(_selected.GrantedPermissions)}");
        }
    }

    /// <summary>启用 / 禁用按钮文案（随选中状态变化）。</summary>
    public string ToggleEnabledLabel => _selected is null
        ? "启用 / 禁用"
        : (_selected.State == "disabled" ? "启用插件" : "禁用插件");

    /// <summary>状态行文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>是否正在执行发现 / 操作（防重入）。</summary>
    public bool IsBusy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    /// <summary>重新发现（<paramref name="discover"/> 为 true）或仅列出当前插件并刷新列表。</summary>
    /// <param name="discover">是否重新扫描插件目录。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshAsync(bool discover = true, CancellationToken ct = default)
    {
        if (_useCase is null || _busy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = discover
                ? await _useCase.DiscoverAsync(ct).ConfigureAwait(false)
                : await _useCase.ListAsync(ct).ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = "⚠ 读取插件失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            var keepId = _selected?.Id;
            Plugins.Clear();
            foreach (var plugin in result.Value)
            {
                Plugins.Add(plugin);
            }

            Selected = Plugins.FirstOrDefault(plugin => plugin.Id == keepId) ?? Plugins.FirstOrDefault();
            StatusText = Plugins.Count == 0
                ? "未发现插件：插件目录为空或清单非法（详见日志 PLG-2001）。"
                : $"共 {Plugins.Count} 个插件（{Plugins.Count(plugin => plugin.State == "loaded")} 个已加载，{Plugins.Count(plugin => plugin.State == "pendingpermission")} 个待授权）。";
        }
        catch (Exception ex)
        {
            StatusText = "⚠ 读取插件失败：" + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>启用 / 禁用插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="enabled">是否启用。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default) =>
        ExecuteAsync(
            () => _useCase?.SetEnabledAsync(new SetPluginEnabledCommand(pluginId, enabled), ct)!,
            enabled ? "启用" : "禁用");

    /// <summary>授予 / 撤销插件权限（撤销后已加载插件由服务立即卸载）。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="permissions">权限位。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> GrantAsync(string pluginId, PluginPermissionsDto permissions, CancellationToken ct = default) =>
        ExecuteAsync(
            () => _useCase?.GrantPermissionsAsync(new GrantPluginPermissionsCommand(pluginId, permissions), ct)!,
            "更新权限");

    /// <summary>重载插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> ReloadAsync(string pluginId, CancellationToken ct = default) =>
        ExecuteAsync(() => _useCase?.ReloadAsync(new ReloadPluginCommand(pluginId), ct)!, "重载");

    /// <summary>加载插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> LoadAsync(string pluginId, CancellationToken ct = default) =>
        ExecuteAsync(() => _useCase?.LoadAsync(new LoadPluginCommand(pluginId), ct)!, "加载");

    /// <summary>卸载插件。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> UnloadAsync(string pluginId, CancellationToken ct = default) =>
        ExecuteAsync(() => _useCase?.UnloadAsync(new UnloadPluginCommand(pluginId), ct)!, "卸载");

    /// <summary>读取某项权限位。</summary>
    /// <param name="permissions">权限位。</param>
    /// <param name="name">权限名称（<see cref="PermissionOptions"/> 中的 Name）。</param>
    public static bool PermissionEnabled(PluginPermissionsDto permissions, string name)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return name switch
        {
            "ReadPackets" => permissions.ReadPackets,
            "ReadDecryptedPayload" => permissions.ReadDecryptedPayload,
            "WritePacketFormats" => permissions.WritePacketFormats,
            "WriteNotes" => permissions.WriteNotes,
            "ProposeModification" => permissions.ProposeModification,
            "RegisterAnalyzer" => permissions.RegisterAnalyzer,
            "RegisterFilterField" => permissions.RegisterFilterField,
            "RegisterKnowledge" => permissions.RegisterKnowledge,
            "RegisterUiPanel" => permissions.RegisterUiPanel,
            "NetworkAccess" => permissions.NetworkAccess,
            "FileSandbox" => permissions.FileSandbox,
            _ => false,
        };
    }

    /// <summary>设置某项权限位并返回新的权限 DTO。</summary>
    /// <param name="permissions">原权限位。</param>
    /// <param name="name">权限名称。</param>
    /// <param name="value">是否授予。</param>
    public static PluginPermissionsDto WithPermission(PluginPermissionsDto permissions, string name, bool value)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return new PluginPermissionsDto(
            name == "ReadPackets" ? value : permissions.ReadPackets,
            name == "ReadDecryptedPayload" ? value : permissions.ReadDecryptedPayload,
            name == "WritePacketFormats" ? value : permissions.WritePacketFormats,
            name == "WriteNotes" ? value : permissions.WriteNotes,
            name == "ProposeModification" ? value : permissions.ProposeModification,
            name == "RegisterAnalyzer" ? value : permissions.RegisterAnalyzer,
            name == "RegisterFilterField" ? value : permissions.RegisterFilterField,
            name == "RegisterKnowledge" ? value : permissions.RegisterKnowledge,
            name == "RegisterUiPanel" ? value : permissions.RegisterUiPanel,
            name == "NetworkAccess" ? value : permissions.NetworkAccess,
            name == "FileSandbox" ? value : permissions.FileSandbox);
    }

    /// <summary>已授予权限的中文摘要（未授予返回「未授予任何权限」）。</summary>
    /// <param name="permissions">权限位。</param>
    public static string PermissionsSummary(PluginPermissionsDto permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        var labels = PermissionOptions
            .Where(option => PermissionEnabled(permissions, option.Name))
            .Select(option => option.Label)
            .ToArray();
        return labels.Length == 0 ? "未授予任何权限" : string.Join("、", labels);
    }

    /// <summary>插件形态中文标签。</summary>
    /// <param name="kind">形态标识。</param>
    public static string KindLabel(string? kind) => kind?.ToLowerInvariant() switch
    {
        "declarative" => "声明式",
        "dotnet" => "进程内 .NET",
        "processisolated" => "进程外宿主",
        _ => kind ?? "未知",
    };

    /// <summary>插件状态中文标签。</summary>
    /// <param name="state">状态标识。</param>
    public static string StateLabel(string? state) => state?.ToLowerInvariant() switch
    {
        "discovered" => "已发现",
        "pendingpermission" => "待授权",
        "loaded" => "已加载",
        "disabled" => "已禁用",
        "failed" => "失败",
        "incompatible" => "不兼容",
        "unloaded" => "已卸载",
        _ => state ?? "未知",
    };

    private async Task<bool> ExecuteAsync(Func<Task<NetLens.Kernel.Primitives.Result<PluginInfoDto>>?> action, string label)
    {
        if (_useCase is null)
        {
            StatusText = "⚠ 插件服务未接入：当前宿主没有 ManagePluginsUseCase。";
            return false;
        }

        try
        {
            var pending = action();
            if (pending is null)
            {
                StatusText = "⚠ 插件服务未接入：当前宿主没有 ManagePluginsUseCase。";
                return false;
            }

            var result = await pending.ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"⚠ {label}失败：{result.Error?.Message ?? "未知原因"}";
                return false;
            }

            var updated = result.Value;
            var index = -1;
            for (var i = 0; i < Plugins.Count; i++)
            {
                if (string.Equals(Plugins[i].Id, updated.Id, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                Plugins[index] = updated;
            }
            else
            {
                Plugins.Add(updated);
            }

            Selected = updated;
            StatusText = $"{label}完成：{updated.Name} → {StateLabel(updated.State)}。";
            return true;
        }
        catch (Exception ex)
        {
            StatusText = $"⚠ {label}失败：" + ex.Message;
            return false;
        }
    }
}
