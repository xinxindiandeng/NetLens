namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Ai;

/// <summary>保存 AI Provider 配置命令（§6.1：<c>SaveAiProviderCommand</c>）。</summary>
/// <param name="Provider">Provider 配置（不含 Key）。</param>
public sealed record SaveAiProviderCommand(AiProviderDto Provider);

/// <summary>测试 AI Provider 连接命令（§6.1：<c>TestAiProviderCommand</c>）。</summary>
/// <param name="ProviderId">Provider 标识。</param>
/// <param name="Prompt">测试问题（可空 = 默认短句）。</param>
public sealed record TestAiProviderCommand(string ProviderId, string? Prompt = null);

/// <summary>切换当前生效 Provider 命令（<c>null</c> 表示关闭 AI、全部走离线回退）。</summary>
/// <param name="ProviderId">Provider 标识或 <c>null</c>。</param>
public sealed record SetActiveAiProviderCommand(string? ProviderId);

/// <summary>保存或清除 AI Provider API Key 命令（空白 = 清除；Key 只进凭据存储）。</summary>
/// <param name="ProviderId">Provider 标识。</param>
/// <param name="ApiKey">API Key（可空或空白表示清除）。</param>
public sealed record SetAiProviderKeyCommand(string ProviderId, string? ApiKey);

/// <summary>重置 AI Provider 断路器命令（排查后可立即重试）。</summary>
/// <param name="ProviderId">Provider 标识（可空 = 全部重置）。</param>
public sealed record ResetAiCircuitCommand(string? ProviderId = null);

/// <summary>
/// 用例：AI Provider 的列出、保存、切换、Key 管理、连接测试与断路器重置（§6.1 <c>ManageProvidersUseCase</c>）。
/// 只做执行边界与参数校验，持久化、脱敏、降级与熔断全部由 <see cref="AiProviderSettingsService"/> 负责。
/// </summary>
public sealed class ManageProvidersUseCase
{
    private const string DefaultTestPrompt = "请用一句话确认连接正常。";

    private readonly AiProviderSettingsService _settings;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="settings">AI Provider 设置服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManageProvidersUseCase(AiProviderSettingsService settings, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(runner);
        _settings = settings;
        _runner = runner;
    }

    /// <summary>列出全部 Provider 展示行（配置 + 是否已设 Key + 是否当前生效）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<AiProviderSummary>>> ListAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-ai-providers",
            async token => Result<IReadOnlyList<AiProviderSummary>>.Success(await _settings.GetSummariesAsync(token).ConfigureAwait(false)),
            ct);

    /// <summary>保存单个 Provider 配置并返回刷新后的展示行；标识 / 地址 / 模型非法返回校验失败。</summary>
    /// <param name="command">保存命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<AiProviderSummary>>> SaveAsync(SaveAiProviderCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "save-ai-provider",
            async token =>
            {
                var provider = command.Provider
                    ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_command", "Provider 配置不能为空。"));
                await _settings.SaveProviderAsync(new AiProviderConfig(provider.Id, provider.BaseUrl, provider.Model, provider.Enabled), token).ConfigureAwait(false);
                return Result<IReadOnlyList<AiProviderSummary>>.Success(await _settings.GetSummariesAsync(token).ConfigureAwait(false));
            },
            ct);
    }

    /// <summary>测试指定 Provider 连接（不影响当前生效选择）；返回耗时与回答 / 失败原因。</summary>
    /// <param name="command">测试命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AiProviderTestResult>> TestAsync(TestAiProviderCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "test-ai-provider",
            async token =>
            {
                var prompt = string.IsNullOrWhiteSpace(command.Prompt) ? DefaultTestPrompt : command.Prompt.Trim();
                var result = await _settings.TestAsync(command.ProviderId, prompt, token).ConfigureAwait(false);
                return Result<AiProviderTestResult>.Success(result);
            },
            ct);
    }

    /// <summary>切换当前生效 Provider（<c>null</c> 表示关闭 AI）；未知标识返回校验失败。</summary>
    /// <param name="command">切换命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<AiProviderSummary>>> SetActiveAsync(SetActiveAiProviderCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "set-active-ai-provider",
            async token =>
            {
                await _settings.SetActiveAsync(command.ProviderId, token).ConfigureAwait(false);
                return Result<IReadOnlyList<AiProviderSummary>>.Success(await _settings.GetSummariesAsync(token).ConfigureAwait(false));
            },
            ct);
    }

    /// <summary>保存或清除 API Key；返回当前是否已保存 Key（Key 本身不回显）。</summary>
    /// <param name="command">Key 命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> SetApiKeyAsync(SetAiProviderKeyCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "set-ai-provider-key",
            async token =>
            {
                await _settings.SetApiKeyAsync(command.ProviderId, command.ApiKey, token).ConfigureAwait(false);
                return Result<bool>.Success(await _settings.HasApiKeyAsync(command.ProviderId, token).ConfigureAwait(false));
            },
            ct);
    }

    /// <summary>重置断路器；返回重置后是否仍处于打开状态（正常应为 <c>false</c>）。</summary>
    /// <param name="command">重置命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> ResetCircuitAsync(ResetAiCircuitCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "reset-ai-circuit",
            token =>
            {
                token.ThrowIfCancellationRequested();
                _settings.ResetCircuit(command.ProviderId);
                var open = !string.IsNullOrWhiteSpace(command.ProviderId) && _settings.IsCircuitOpen(command.ProviderId!);
                return Task.FromResult(Result<bool>.Success(open));
            },
            ct);
    }
}
