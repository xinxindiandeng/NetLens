namespace NetLens.UI;

using System.Globalization;
using System.Text;
using NetLens.Application.Dto;

/// <summary>协议树详情文本渲染（资料库页与抓包页共用，避免两处复制格式化逻辑）。</summary>
internal static class PacketTextFormatter
{
    /// <summary>把包详情 DTO 渲染成多行文本。</summary>
    public static string FormatDetail(PacketDetailDto detail)
    {
        var builder = new StringBuilder(1024);
        builder.AppendLine(string.Create(
            CultureInfo.InvariantCulture,
            $"包 #{detail.Sequence}（ID {detail.Id}） {detail.Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}  协议 {detail.TopProtocol}/{detail.AppProtocol}  长度 {detail.CapturedLength}/{detail.OriginalLength}  方向 {detail.Direction}  结论 {detail.Verdict}/{detail.Outcome}"));
        if (detail.Classification is { } classification)
        {
            builder.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"分类：{classification.PrimaryCategory}（置信度 {classification.Confidence:0.##}，风险 {classification.Risk}，来源 {classification.Source}）"));
        }

        if (detail.Root is null)
        {
            builder.AppendLine("（无协议树）");
        }
        else
        {
            AppendNode(builder, detail.Root, 0);
        }

        if (detail.Experts.Count > 0)
        {
            builder.AppendLine($"专家信息（{detail.Experts.Count} 条）：");
            foreach (var expert in detail.Experts)
            {
                builder.AppendLine($"  ! [{expert.Severity}] {expert.Dissector}/{expert.Id}：{expert.Summary}" + (string.IsNullOrEmpty(expert.Detail) ? string.Empty : $" — {expert.Detail}"));
            }
        }

        return builder.ToString();
    }

    private static void AppendNode(StringBuilder builder, ProtocolNodeDto node, int depth)
    {
        var indent = new string(' ', depth * 2);
        builder.AppendLine($"{indent}[{node.FilterName}] {node.DisplayName}  off={node.Offset} len={node.Length}  {node.Summary}");
        foreach (var field in node.Fields)
        {
            builder.AppendLine($"{indent}  {field.FilterName} = {field.DisplayValue}  （{field.DisplayName}，{field.Type}，off={field.Offset} len={field.Length}）");
        }

        foreach (var expert in node.Experts)
        {
            builder.AppendLine($"{indent}  ! [{expert.Severity}] {expert.Id}：{expert.Summary}");
        }

        foreach (var child in node.Children)
        {
            AppendNode(builder, child, depth + 1);
        }
    }
}
