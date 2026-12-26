namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Plugins;

/// <summary>列出插件查询。</summary>
public sealed record ListPluginsQuery;

/// <summary>启用 / 禁用插件命令。</summary>
/// <param name="PluginId">插件标识。</param>
/// <param name="Enabled">是否启用。</param>
public sealed record SetPluginEnabledCommand(string PluginId, bool Enabled);

/// <summary>授予 / 撤销插件权限命令（授权变更需调用方二次确认，服务写 <c>PLG-1002</c> 审计）。</summary>
/// <param name="PluginId">插件标识。</param>
/// <param name="Permissions">权限位。</param>
public sealed record GrantPluginPermissionsCommand(string PluginId, PluginPermissionsDto Permissions);

/// <summary>重载插件命令。</summary>
/// <param name="PluginId">插件标识。</param>
public sealed record ReloadPluginCommand(string PluginId);

/// <summary>加载插件命令。</summary>
/// <param name="PluginId">插件标识。</param>
public sealed record LoadPluginCommand(string PluginId);

/// <summary>卸载插件命令。</summary>
/// <param name="PluginId">插件标识。</param>
public sealed record UnloadPluginCommand(string PluginId);

/// <summary>
/// 用例：插件管理（§6.1 / §14.2 <c>ManagePluginsUseCase</c>）：发现 / 列表、启用停用、权限授权与重载；
/// 经 <see cref="PluginService"/> 编排，插件不支持或清单非法由服务抛出中文原因。
/// </summary>
public sealed class ManagePluginsUseCase
{
    private readonly PluginService _plugins;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="plugins">插件服务门面。</param>
    /// <param name="runner">用例执行器。</param>
    public ManagePluginsUseCase(PluginService plugins, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(runner);
        _plugins = plugins;
        _runner = runner;
    }

    /// <summary>重新发现插件并返回列表。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<PluginInfoDto>>> DiscoverAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "discover-plugins",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var list = await _plugins.DiscoverAsync(token).ConfigureAwait(false);
                return Result<IReadOnlyList<PluginInfoDto>>.Success(ToDto(list));
            },
            ct);

    /// <summary>列出当前插件（不重新扫描；空列表时请先调用发现）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<PluginInfoDto>>> ListAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-plugins",
            token =>
            {
                token.ThrowIfCancellationRequested();
                return Task.FromResult(Result<IReadOnlyList<PluginInfoDto>>.Success(ToDto(_plugins.List())));
            },
            ct);

    /// <summary>启用 / 禁用插件。</summary>
    /// <param name="command">启停命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PluginInfoDto>> SetEnabledAsync(SetPluginEnabledCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "set-plugin-enabled",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var id = RequirePluginId(command.PluginId);
                var info = await _plugins.SetEnabledAsync(id, command.Enabled, token).ConfigureAwait(false);
                return Result<PluginInfoDto>.Success(ToDto(info));
            },
            ct);
    }

    /// <summary>授予 / 撤销插件权限。</summary>
    /// <param name="command">授权命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PluginInfoDto>> GrantPermissionsAsync(GrantPluginPermissionsCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "grant-plugin-permissions",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var id = RequirePluginId(command.PluginId);
                var permissions = command.Permissions
                    ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.plugins.invalid_permissions", "插件权限不能为空。"));
                var info = await _plugins.GrantPermissionsAsync(id, permissions.ToModel(), token).ConfigureAwait(false);
                return Result<PluginInfoDto>.Success(ToDto(info));
            },
            ct);
    }

    /// <summary>重载插件。</summary>
    /// <param name="command">重载命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PluginInfoDto>> ReloadAsync(ReloadPluginCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "reload-plugin",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var id = RequirePluginId(command.PluginId);
                var info = await _plugins.ReloadAsync(id, token).ConfigureAwait(false);
                return Result<PluginInfoDto>.Success(ToDto(info));
            },
            ct);
    }

    /// <summary>加载插件（权限未授予时由插件管理器返回失败状态）。</summary>
    /// <param name="command">加载命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PluginInfoDto>> LoadAsync(LoadPluginCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "load-plugin",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var id = RequirePluginId(command.PluginId);
                var info = await _plugins.LoadAsync(id, token).ConfigureAwait(false);
                return Result<PluginInfoDto>.Success(ToDto(info));
            },
            ct);
    }

    /// <summary>卸载插件（回滚已登记扩展点）。</summary>
    /// <param name="command">卸载命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PluginInfoDto>> UnloadAsync(UnloadPluginCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "unload-plugin",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var id = RequirePluginId(command.PluginId);
                var info = await _plugins.UnloadAsync(id, token).ConfigureAwait(false);
                return Result<PluginInfoDto>.Success(ToDto(info));
            },
            ct);
    }

    private static string RequirePluginId(string? pluginId)
    {
        var id = (pluginId ?? string.Empty).Trim();
        if (id.Length == 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.plugins.invalid_id", "插件标识不能为空。"));
        }

        return id;
    }

    private IReadOnlyList<PluginInfoDto> ToDto(IReadOnlyList<PluginInfo> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Select(ToDto)];
    }

    private PluginInfoDto ToDto(PluginInfo info) =>
        new(
            info.Id,
            info.Name,
            info.Version,
            info.Kind.ToString().ToLowerInvariant(),
            info.State.ToString().ToLowerInvariant(),
            info.Capabilities,
            PluginPermissionsDto.FromModel(_plugins.GrantedPermissions(info.Id)),
            info.FailureCount,
            info.LastError);
}
