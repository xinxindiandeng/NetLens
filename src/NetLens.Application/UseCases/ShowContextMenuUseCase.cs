namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Menus;
using NetLens.Kernel.Primitives;
using NetLens.Services.ContextMenu;

/// <summary>上下文菜单命令（§24.2）：目标 + 触发方式。</summary>
/// <param name="Target">菜单目标（包 / 字节选区 / 字段 / 标签 / 会话行 / 流 / 规则 / 插件）。</param>
/// <param name="Trigger">触发方式（右键 / 长按 / 键盘 / 溢出按钮）。</param>
public sealed record ShowContextMenuCommand(
    ContextMenuTarget Target,
    ContextMenuTrigger Trigger = ContextMenuTrigger.SecondaryClick);

/// <summary>
/// 上下文菜单用例（§24.2）：把 <see cref="ContextMenuService.BuildAsync"/> 收进应用层，统一走
/// <see cref="UseCaseRunner"/> 的结果日志与异常分类。只产出菜单模型，不执行命令、不渲染
/// （渲染归平台 <see cref="IContextMenuRenderer"/>）。
/// </summary>
public sealed class ShowContextMenuUseCase
{
    private readonly ContextMenuService _menus;
    private readonly UseCaseRunner _runner;

    /// <summary>构造上下文菜单用例。</summary>
    /// <param name="menus">上下文菜单服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ShowContextMenuUseCase(ContextMenuService menus, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(runner);
        _menus = menus;
        _runner = runner;
    }

    /// <summary>为目标与触发方式构建菜单模型（不执行任何命令）。</summary>
    /// <param name="command">菜单命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ContextMenuModel>> ExecuteAsync(ShowContextMenuCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "show-context-menu",
            async token =>
            {
                if (command.Target is null)
                {
                    return Result<ContextMenuModel>.Failure(new ErrorInfo(ErrorKind.Validation, "app.context_menu.target_required", "上下文菜单目标不能为空。"));
                }

                var model = await _menus.BuildAsync(command.Target, command.Trigger, token).ConfigureAwait(false);
                return Result<ContextMenuModel>.Success(model);
            },
            ct);
    }
}
