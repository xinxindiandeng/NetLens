namespace NetLens.Cli.Commands;

using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;
using NetLens.Kernel.Primitives;

/// <summary>
/// 命令 <c>knowledge</c>：包知识助手（<c>ask</c> / <c>search</c> / <c>traits</c> / <c>field</c> / <c>paths</c> / <c>gaps</c>）。
/// 离线优先，<c>--llm</c> 仅在服务注入 AI 引擎时尝试润色并回退离线；引用由服务校验后输出。
/// </summary>
internal sealed class KnowledgeCommand
{
    private const string Actions = "ask, search, traits, field, paths, gaps";
    private readonly QueryPacketKnowledgeUseCase _knowledge;

    public KnowledgeCommand(QueryPacketKnowledgeUseCase knowledge)
    {
        ArgumentNullException.ThrowIfNull(knowledge);
        _knowledge = knowledge;
    }

    public Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var action = invocation.Positionals.Count > 0 ? invocation.Positionals[0].ToLowerInvariant() : string.Empty;
        var target = invocation.Positionals.Count > 1 ? invocation.Positionals[1] : null;
        return action switch
        {
            "ask" => AskAsync(target, invocation, ctx, ct),
            "search" => SearchAsync(target, invocation, ctx, ct),
            "traits" => TraitsAsync(target, ctx, ct),
            "field" => FieldAsync(target, invocation, ctx, ct),
            "paths" => PathsAsync(target ?? invocation.GetOption("--protocol"), ctx, ct),
            "gaps" => GapsAsync(ctx),
            _ => Task.FromResult(CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "action", Actions))),
        };
    }

    private static bool RequireTarget(string? target, string action, CliContext ctx)
    {
        if (!string.IsNullOrWhiteSpace(target))
        {
            return true;
        }

        CliOutput.Usage(ctx, ctx.F("Validation.Knowledge.TargetRequired", action));
        return false;
    }

    private async Task<int> AskAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, "ask", ctx))
        {
            return 2;
        }

        var result = await _knowledge.AskAsync(
            new AskPacketKnowledgeQuery(new PacketKnowledgeQueryDto(
                "ask",
                Question: target,
                Protocol: invocation.GetOption("--protocol"),
                AllowLlm: invocation.Flag("--llm"))),
            ct).ConfigureAwait(false);
        return PrintAnswer(result, ctx);
    }

    private async Task<int> SearchAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, "search", ctx))
        {
            return 2;
        }

        var result = await _knowledge.AskAsync(
            new AskPacketKnowledgeQuery(new PacketKnowledgeQueryDto(
                "search",
                Question: target,
                Protocol: invocation.GetOption("--protocol"))),
            ct).ConfigureAwait(false);
        return PrintAnswer(result, ctx);
    }

    private async Task<int> TraitsAsync(string? target, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, "traits", ctx))
        {
            return 2;
        }

        if (!CliNumbers.TryLong(target, out var packetId) || packetId <= 0)
        {
            CliOutput.Usage(ctx, ctx.F("Validation.Knowledge.InvalidNumber", "packetId", target));
            return 2;
        }

        var result = await _knowledge.GetTraitsAsync(new GetPacketTraitsQuery(packetId), ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error ?? new ErrorInfo(ErrorKind.Validation, "app.knowledge.packet_required", "包 ID 非法。"));
        }

        var traits = result.Value ?? [];
        ctx.Output.WriteLine(ctx.F("Out.Knowledge.TraitsHeader", traits.Count));
        foreach (var trait in traits)
        {
            ctx.Output.WriteLine(ctx.F("Out.Knowledge.Trait", trait.Title, trait.Protocol, trait.Confidence, trait.EvidenceSummary));
        }

        return 0;
    }

    private async Task<int> FieldAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, "field", ctx))
        {
            return 2;
        }

        var result = await _knowledge.GetFieldHelpAsync(
            new GetFieldHelpQuery(invocation.GetOption("--protocol") ?? string.Empty, target!, invocation.GetOption("--value")),
            ct).ConfigureAwait(false);
        return PrintAnswer(result, ctx);
    }

    private async Task<int> PathsAsync(string? protocol, CliContext ctx, CancellationToken ct)
    {
        var result = await _knowledge.ListLearningPathsAsync(protocol, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error ?? new ErrorInfo(ErrorKind.Validation, "app.knowledge.invalid_protocol", "协议非法。"));
        }

        var paths = result.Value ?? [];
        if (paths.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Knowledge.PathsEmpty"));
            return 0;
        }

        ctx.Output.WriteLine(ctx.F("Out.Knowledge.PathsHeader", paths.Count));
        foreach (var path in paths)
        {
            ctx.Output.WriteLine(ctx.F("Out.Knowledge.PathLine", path.Title, path.Description, path.Steps.Count, path.Level));
        }

        return 0;
    }

    private Task<int> GapsAsync(CliContext ctx)
    {
        var gaps = _knowledge.GetGaps();
        if (gaps.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Knowledge.GapsEmpty"));
            return Task.FromResult(0);
        }

        ctx.Output.WriteLine(ctx.F("Out.Knowledge.GapsHeader", gaps.Count));
        foreach (var gap in gaps)
        {
            ctx.Output.WriteLine(ctx.F("Out.Knowledge.GapLine", gap.NormalizedQuestion, gap.Count));
        }

        return Task.FromResult(0);
    }

    private static int PrintAnswer(Result<KnowledgeAnswerDto> result, CliContext ctx)
    {
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error ?? new ErrorInfo(ErrorKind.Internal, "app.knowledge.failed", "知识查询失败。"));
        }

        var answer = result.Value ?? throw new InvalidOperationException("知识查询成功但结果为空。");
        ctx.Output.WriteLine(answer.Answer);
        for (var i = 0; i < answer.Citations.Count; i++)
        {
            var citation = answer.Citations[i];
            ctx.Output.WriteLine(ctx.F("Out.Knowledge.Citation", i + 1, citation.Title, citation.Snippet));
        }

        ctx.Output.WriteLine(ctx.F("Out.Knowledge.AnswerSource", answer.Source, answer.Confidence));
        return 0;
    }
}
