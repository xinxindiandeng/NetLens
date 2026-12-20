namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Cli.Formatting;

/// <summary>包列表表格渲染（show 与 import --show 共用）：按显示宽度对齐，表头随语言切换。</summary>
internal static class PacketTable
{
    public static void Print(CliContext ctx, PacketPageDto page)
    {
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Sequence"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.Time"))
            .AddColumn(ctx.T("Hdr.Protocol"))
            .AddColumn(ctx.T("Hdr.App"))
            .AddColumn(ctx.T("Hdr.Direction"))
            .AddColumn(ctx.T("Hdr.Length"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.FlowSummary"));
        foreach (var row in page.Items)
        {
            var length = row.CapturedLength == row.OriginalLength
                ? row.CapturedLength.ToString(CultureInfo.InvariantCulture)
                : $"{row.CapturedLength.ToString(CultureInfo.InvariantCulture)}/{row.OriginalLength.ToString(CultureInfo.InvariantCulture)}";
            table.AddRow(
                row.Sequence.ToString(CultureInfo.InvariantCulture),
                row.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                row.TopProtocol.ToString(),
                row.AppProtocol.ToString(),
                row.Direction.ToString(),
                length,
                row.Flow ?? "-");
        }

        table.Print(ctx.Output);
        var next = page.HasMore ? ctx.F("Out.Show.NextPage", page.NextAfterSequence) : string.Empty;
        ctx.Output.WriteLine(ctx.F("Out.Show.Footer", page.Items.Count, next));
    }
}
