namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;

/// <summary>单包详情渲染（packet 与 import --detail 共用），标签与提示随语言切换。</summary>
internal static class PacketDetailPrinter
{
    public static void Print(CliContext ctx, PacketDetailDto detail)
    {
        ctx.Output.WriteLine(ctx.F("Out.Packet.Title", detail.Id, detail.SessionId, detail.Sequence));
        ctx.Output.WriteLine(ctx.F(
            "Out.Packet.Info",
            detail.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
            detail.Direction,
            detail.CapturedLength,
            detail.OriginalLength));
        ctx.Output.WriteLine(ctx.F("Out.Packet.Protocols", detail.TopProtocol, detail.AppProtocol, detail.Outcome));
        if (detail.Classification is { } classification)
        {
            ctx.Output.WriteLine(ctx.F(
                "Out.Packet.Classification",
                classification.PrimaryCategory,
                string.Join(", ", classification.Categories),
                classification.Risk,
                classification.Confidence,
                classification.Source));
            if (!string.IsNullOrEmpty(classification.ContentType))
            {
                ctx.Output.WriteLine(ctx.F("Out.Packet.ContentType", classification.ContentType));
            }

            if (classification.RiskTags.Count > 0)
            {
                ctx.Output.WriteLine(ctx.F("Out.Packet.RiskTags", string.Join(", ", classification.RiskTags)));
            }

            if (classification.ColorBackground is not null)
            {
                ctx.Output.WriteLine(ctx.F(
                    "Out.Packet.Color",
                    classification.ColorBackground,
                    classification.ColorForeground,
                    classification.ColorRuleId));
            }
        }

        if (detail.Root is not null)
        {
            PrintNode(ctx, detail.Root, 0);
        }

        if (detail.Experts.Count > 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.Packet.Experts"));
            foreach (var expert in detail.Experts)
            {
                ctx.Output.WriteLine(ctx.F("Out.Packet.ExpertItem", expert.Severity, expert.Id, expert.Dissector, expert.Summary));
            }
        }
    }

    private static void PrintNode(CliContext ctx, ProtocolNodeDto node, int depth)
    {
        var indent = new string(' ', depth * 2 + 2);
        ctx.Output.WriteLine(ctx.F("Out.Packet.Node", indent, node.DisplayName, node.Offset, node.Length, node.Summary));
        foreach (var field in node.Fields)
        {
            ctx.Output.WriteLine(ctx.F("Out.Packet.Field", indent, field.DisplayName, field.DisplayValue));
        }

        foreach (var child in node.Children)
        {
            PrintNode(ctx, child, depth + 1);
        }
    }
}
