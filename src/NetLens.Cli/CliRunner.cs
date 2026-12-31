namespace NetLens.Cli;

using System.Text;
using NetLens.Application.UseCases;
using NetLens.Cli.Commands;
using NetLens.Cli.Composition;
using NetLens.Cli.Localization;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Composition;
using NetLens.Services.Replay;

/// <summary>
/// CLI 运行器（与 <see cref="Console"/> 解耦）：参数解析 → 全局选项（语言/编码/数据库）→ 构建组合根 → 分派命令。
/// 输出写入由调用方注入的 <see cref="TextWriter"/>，便于测试捕获与断言；<see cref="Program"/> 仅负责接管控制台编码与 Ctrl+C。
/// </summary>
public static class CliRunner
{
    /// <summary>执行一次命令行调用并返回进程退出码（0 成功；1 业务/运行失败；2 用法错误；130 已取消）。</summary>
    /// <param name="args">命令行参数（不含程序名）。</param>
    /// <param name="output">标准输出写入器。</param>
    /// <param name="error">标准错误写入器。</param>
    /// <param name="applyEncoding">把选定编码应用到真实控制台的回调（测试传 <c>null</c>）。</param>
    /// <param name="autoEncoding"><c>--encoding auto</c> 使用的宿主终端原本编码（<c>null</c> 时为 UTF-8）。</param>
    /// <param name="buildGraph">组合根工厂（测试可注入伪网络接口提供者）；<c>null</c> 时用 <see cref="CliComposition.Build"/>。</param>
    /// <param name="environmentLanguage"><c>NETLENS_LANG</c> 环境变量值（测试可显式传入）。</param>
    /// <param name="ct">取消令牌（Ctrl+C）。</param>
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Action<Encoding>? applyEncoding = null,
        Encoding? autoEncoding = null,
        Func<string?, ComponentGraph>? buildGraph = null,
        string? environmentLanguage = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        // 1) 先按原始参数挑语言：帮助与解析错误也必须使用用户请求的语言。
        var language = CliLanguage.ResolveFromArguments(args, environmentLanguage);
        var ctx = new CliContext(output, error, language);

        // 2) 解析：失败输出本地化用法错误（退出码 2）；请求帮助则输出帮助（退出码 0）。
        var outcome = CliParser.Parse(args, CliCatalog.Commands, CliCatalog.GlobalOptions);
        if (outcome.Error is { } parseError)
        {
            return ReportParseError(ctx, parseError);
        }

        if (outcome.HelpRequested)
        {
            CliHelpPrinter.Print(ctx, outcome.HelpCommand);
            return 0;
        }

        var invocation = outcome.Invocation!;

        // 3) 全局选项校验：语言（用于后续全部输出）、输出编码（应用到控制台）。
        if (invocation.Has("--lang"))
        {
            var value = invocation.GetOption("--lang");
            if (!CliLanguage.TryParse(value, out var requested))
            {
                return CliOutput.Usage(ctx, ctx.F("App.InvalidLanguage", value ?? string.Empty));
            }

            ctx = ctx.WithLanguage(requested);
        }

        if (invocation.Has("--encoding"))
        {
            var value = invocation.GetOption("--encoding");
            if (!CliEncodings.TryResolve(value, out var encoding, autoEncoding))
            {
                return CliOutput.Usage(ctx, ctx.F("App.InvalidEncoding", value ?? string.Empty));
            }

            try
            {
                applyEncoding?.Invoke(encoding);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return CliOutput.Usage(ctx, ctx.F("App.InvalidEncoding", value ?? string.Empty));
            }
        }

        // 4) 构建组合根并分派；取消与未预期异常在这里统一转为本地化消息与退出码。
        ComponentGraph? graph = null;
        try
        {
            var databasePath = invocation.GetOption("--db");
            graph = buildGraph is null ? CliComposition.Build(databasePath) : buildGraph(databasePath);
            return await DispatchAsync(invocation, graph, ctx, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ctx.Error.WriteLine(ctx.T("App.Cancelled"));
            return 130;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ctx.Error.WriteLine(ctx.F("App.Failed", ex.Message));
            return 1;
        }
        finally
        {
            graph?.Dispose();
        }
    }

    private static int ReportParseError(CliContext ctx, CliParseError error)
    {
        var message = error.Detail2 is not null
            ? ctx.F(error.Key, error.Detail, error.Detail2)
            : error.Detail is null ? ctx.T(error.Key) : ctx.F(error.Key, error.Detail);
        ctx.Error.WriteLine(ctx.F("Output.UsagePrefix", message));
        if (error.Key is "App.UnknownCommand" or "Parse.MissingCommand" or "App.AmbiguousCommand")
        {
            ctx.Error.WriteLine(ctx.T("Output.HelpHint"));
        }

        return 2;
    }

    private static Task<int> DispatchAsync(CliInvocation invocation, ComponentGraph graph, CliContext ctx, CancellationToken ct) =>
        invocation.CommandName switch
        {
            "import" => new ImportCommand(
                graph.Get<ImportCaptureFileUseCase>(),
                graph.Get<QueryPacketsUseCase>(),
                graph.Get<GetPacketDetailUseCase>(),
                graph.Get<ExportSessionUseCase>()).RunAsync(invocation, ctx, ct),
            "list" => new ListCommand(graph.Get<ListSessionsUseCase>()).RunAsync(invocation, ctx, ct),
            "show" => new QueryCommand(graph.Get<QueryPacketsUseCase>()).RunAsync(invocation, ctx, ct),
            "search" => new SearchCommand(graph.Get<SearchTrafficUseCase>()).RunAsync(invocation, ctx, ct),
            "packet" => new PacketCommand(graph.Get<GetPacketDetailUseCase>(), graph.Get<ExportPayloadUseCase>()).RunAsync(invocation, ctx, ct),
            "export" => new ExportCommand(graph.Get<ExportSessionUseCase>()).RunAsync(invocation, ctx, ct),
            "flows" => new FlowsCommand(graph.Get<ListFlowsUseCase>()).RunAsync(invocation, ctx, ct),
            "follow" => new FollowCommand(graph.Get<FollowFlowUseCase>(), graph.Get<ExportPayloadUseCase>()).RunAsync(invocation, ctx, ct),
            "exchanges" => new ExchangesCommand(graph.Get<ListExchangesUseCase>()).RunAsync(invocation, ctx, ct),
            "exchange" => new ExchangeCommand(graph.Get<GetExchangeDetailUseCase>()).RunAsync(invocation, ctx, ct),
            "apps" => new AppsCommand(graph.Get<ListRunningAppsUseCase>(), graph.Get<ListCapturableAppsUseCase>()).RunAsync(invocation, ctx, ct),
            "cert" => new CertCommand(graph.Get<EnsureCertificateUseCase>()).RunAsync(invocation, ctx, ct),
            "capture" => new CaptureCommand(
                graph.Get<StartCaptureUseCase>(),
                graph.Get<ListNetworkInterfacesUseCase>(),
                graph.Get<GetAppCaptureSummaryUseCase>(),
                graph.Get<UpdateCaptureTargetsUseCase>(),
                graph.Get<ListSessionsUseCase>()).RunAsync(invocation, ctx, ct),
            "knowledge" => new KnowledgeCommand(graph.Get<QueryPacketKnowledgeUseCase>()).RunAsync(invocation, ctx, ct),
            "send" => new SendCommand(graph.Get<SendPacketsUseCase>(), graph.Get<ReplayService>()).RunAsync(invocation, ctx, ct),
            "wx" => new WeChatCommand(
                graph.Get<ManageWeChatConsentUseCase>(),
                graph.Get<ListMiniProgramPackagesUseCase>(),
                graph.Get<ImportMiniProgramPackageUseCase>(),
                graph.Get<UnpackMiniProgramPackageUseCase>(),
                graph.Get<DeleteMiniProgramPackageUseCase>(),
                graph.Get<ListMiniProgramFilesUseCase>(),
                graph.Get<ReadMiniProgramFileUseCase>()).RunAsync(invocation, ctx, ct),
            _ => Task.FromResult(CliOutput.Fail(ctx, new NetLens.Kernel.Primitives.ErrorInfo(
                NetLens.Kernel.Primitives.ErrorKind.NotFound,
                "app.cli.unknown_command",
                ctx.F("App.UnknownCommand", invocation.CommandName)))),
        };
}
