namespace NetLens.Services.Filtering;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Filtering;

/// <summary>显示过滤服务：把表达式编译为 <see cref="ICompiledFilter"/>，并把语法/字段错误映射为结构化错误。</summary>
public sealed class DisplayFilterService
{
    private readonly FilterCompiler _compiler;

    /// <summary>构造显示过滤服务（注册全部内置字段）。公开面不暴露模块类型，保持 Application → Services → Modules 单向依赖。</summary>
    public DisplayFilterService()
    {
        _compiler = new FilterCompiler(FilteringModule.CreateDefaultFieldRegistry());
    }

    /// <summary>编译表达式；失败返回 <see cref="ErrorKind.Validation"/>（错误码来自 <c>FilterError.Code</c>）。</summary>
    public Result<ICompiledFilter> Compile(string expression)
    {
        var result = _compiler.Compile(expression);
        if (result.IsSuccess)
        {
            return Result<ICompiledFilter>.Success(result.Filter!);
        }

        var error = result.Error!;
        return Result<ICompiledFilter>.Failure(new ErrorInfo(
            ErrorKind.Validation,
            error.Code,
            $"过滤器错误（位置 {error.Position}）：{error.Message}",
            error.Hint));
    }
}
