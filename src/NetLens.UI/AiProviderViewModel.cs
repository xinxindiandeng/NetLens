namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Kernel.Errors;
using NetLens.Services.Ai;

/// <summary>
/// AI Provider 设置面板视图模型（UI 规范 §26.4.19）：列出内置 Provider、编辑地址 / 模型、保存或清除 API Key（只回是否已设）、
/// 切换当前生效 Provider（或关闭走离线回退）与测试连接；失败原因中文写状态行，降级统一标注 <c>AI-2001</c>。
/// </summary>
public sealed class AiProviderViewModel : ObservableObject
{
    private readonly AiProviderSettingsService? _service;

    private AiProviderSummary? _selected;
    private string _baseUrlText = string.Empty;
    private string _modelText = string.Empty;
    private string _apiKeyText = string.Empty;
    private string _apiKeyHint = "未设置";
    private string _activeText = "未启用（离线回退）";
    private string _stateText = "未启用：离线回退";
    private string _statusText;
    private string _testPrompt = "请用一句话说明 NetLens 能做什么。";
    private string _testOutput = "尚未测试。";

    /// <summary>构造视图模型。</summary>
    /// <param name="service">Provider 设置服务（可空表示宿主未装配）。</param>
    public AiProviderViewModel(AiProviderSettingsService? service)
    {
        _service = service;
        _statusText = service is null ? "AI Provider 设置服务未装配（宿主未注册服务）" : "尚未读取 AI Provider 设置";
    }

    /// <summary>Provider 列表（配置 + 是否已设 Key + 是否当前生效）。</summary>
    public ObservableCollection<AiProviderSummary> Providers { get; } = [];

    /// <summary>当前选中的 Provider。</summary>
    public AiProviderSummary? Selected => _selected;

    /// <summary>选中 Provider 的标题（未选中时给提示）。</summary>
    public string SelectedTitle => _selected is null ? "未选择 Provider" : $"{_selected.DisplayName}（{_selected.Id}）";

    /// <summary>选中 Provider 的说明。</summary>
    public string SelectedDescription => _selected?.Description ?? "从上方列表选择一个 Provider 后编辑配置。";

    /// <summary>Provider 地址（http / https 绝对 URL）。</summary>
    public string BaseUrlText
    {
        get => _baseUrlText;
        set => SetProperty(ref _baseUrlText, value ?? string.Empty);
    }

    /// <summary>模型标识。</summary>
    public string ModelText
    {
        get => _modelText;
        set => SetProperty(ref _modelText, value ?? string.Empty);
    }

    /// <summary>待保存的 API Key（保存后立即清空，不回显已存 Key）。</summary>
    public string ApiKeyText
    {
        get => _apiKeyText;
        set => SetProperty(ref _apiKeyText, value ?? string.Empty);
    }

    /// <summary>API Key 状态提示（只回是否已设置）。</summary>
    public string ApiKeyHint
    {
        get => _apiKeyHint;
        private set => SetProperty(ref _apiKeyHint, value);
    }

    /// <summary>当前生效 Provider 说明。</summary>
    public string ActiveText
    {
        get => _activeText;
        private set => SetProperty(ref _activeText, value);
    }

    /// <summary>头部状态标签文本。</summary>
    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    /// <summary>状态行文本（失败原因以中文给出）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>测试连接使用的问题。</summary>
    public string TestPrompt
    {
        get => _testPrompt;
        set => SetProperty(ref _testPrompt, value ?? string.Empty);
    }

    /// <summary>测试连接输出（成功回答或失败 / 降级原因）。</summary>
    public string TestOutput
    {
        get => _testOutput;
        private set => SetProperty(ref _testOutput, value);
    }

    /// <summary>读取设置与 Provider 列表。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        try
        {
            var keepId = _selected?.Id;
            var summaries = await _service.GetSummariesAsync(ct).ConfigureAwait(true);
            Providers.Clear();
            foreach (var item in summaries)
            {
                Providers.Add(item);
            }

            var active = summaries.FirstOrDefault(item => item.IsActive);
            ActiveText = active is null
                ? "未启用（离线回退）"
                : $"{active.DisplayName}（{active.Id}）· {active.Model}";
            StateText = active is null ? "未启用：离线回退" : $"已启用：{active.Id}";
            var next = summaries.FirstOrDefault(item => string.Equals(item.Id, keepId, StringComparison.OrdinalIgnoreCase))
                ?? active
                ?? (summaries.Count > 0 ? summaries[0] : null);
            ApplySelection(next);
            StatusText = $"已读取设置：{summaries.Count} 个 Provider，当前生效：{active?.Id ?? "未启用（离线回退）"}";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>选中指定 Provider 并回填表单（不回显已存 Key）。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public void Select(string providerId)
    {
        var item = Providers.FirstOrDefault(row => string.Equals(row.Id, providerId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            StatusText = $"失败：Provider「{providerId}」不在列表中。";
            return;
        }

        ApplySelection(item);
        StatusText = $"已选择 Provider「{item.Id}」";
    }

    /// <summary>保存选中 Provider 的地址与模型（校验失败给中文原因）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        if (_selected is null)
        {
            StatusText = "失败：请先选择一个 Provider。";
            return;
        }

        try
        {
            var id = _selected.Id;
            await _service.SaveProviderAsync(new AiProviderConfig(id, BaseUrlText, ModelText), ct).ConfigureAwait(true);
            await RefreshAsync(ct).ConfigureAwait(true);
            StatusText = $"已保存 Provider「{id}」配置（地址 / 模型；API Key 不写入设置文件）。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>把选中 Provider 设为当前生效。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task SetActiveAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        if (_selected is null)
        {
            StatusText = "失败：请先选择一个 Provider。";
            return;
        }

        try
        {
            var id = _selected.Id;
            await _service.SetActiveAsync(id, ct).ConfigureAwait(true);
            await RefreshAsync(ct).ConfigureAwait(true);
            StatusText = $"当前生效 Provider：{id}";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>关闭 AI（当前生效置空，后续提问走离线回退）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task ClearActiveAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        try
        {
            await _service.SetActiveAsync(null, ct).ConfigureAwait(true);
            await RefreshAsync(ct).ConfigureAwait(true);
            StatusText = "已关闭 AI：后续提问走离线回退（记 AI-2001）。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>保存输入框中的 API Key（空白表示清除）；保存后清空输入框。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task SaveApiKeyAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        if (_selected is null)
        {
            StatusText = "失败：请先选择一个 Provider。";
            return;
        }

        try
        {
            var id = _selected.Id;
            var clearing = string.IsNullOrWhiteSpace(ApiKeyText);
            await _service.SetApiKeyAsync(id, ApiKeyText, ct).ConfigureAwait(true);
            ApiKeyText = string.Empty;
            await RefreshAsync(ct).ConfigureAwait(true);
            StatusText = clearing
                ? $"已清除 Provider「{id}」的 API Key。"
                : $"已保存 Provider「{id}」的 API Key（仅保存在本次进程内存，不写入设置文件）。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>测试选中 Provider 的连接（不改变当前生效选择）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task TestAsync(CancellationToken ct = default)
    {
        if (_service is null)
        {
            StatusText = "失败：AI Provider 设置服务未装配。";
            return;
        }

        if (_selected is null)
        {
            StatusText = "失败：请先选择一个 Provider。";
            return;
        }

        try
        {
            var id = _selected.Id;
            StatusText = $"正在测试 Provider「{id}」…";
            var result = await _service.TestAsync(id, TestPrompt, ct).ConfigureAwait(true);
            TestOutput = result.Ok
                ? $"成功（{result.ElapsedMs} ms，模型 {result.Model ?? "—"}）：\n{result.Message}"
                : $"失败 / 已降级离线（{result.ElapsedMs} ms，{result.ErrorCode ?? "—"}）：\n{result.Message}";
            StatusText = result.Ok
                ? $"测试连接成功：{id}（{result.ElapsedMs} ms）"
                : $"测试未通过：{id} 已降级离线（{result.ErrorCode ?? "AI-2001"}）。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;

    private void ApplySelection(AiProviderSummary? item)
    {
        _selected = item;
        BaseUrlText = item?.BaseUrl ?? string.Empty;
        ModelText = item?.Model ?? string.Empty;
        ApiKeyText = string.Empty;
        ApiKeyHint = item is null
            ? "未设置"
            : item.HasApiKey
                ? "已保存（仅进程内存，不回显）"
                : item.RequiresApiKey ? "未设置（该 Provider 通常需要 API Key）" : "未设置（可选）";
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedDescription));
    }
}
