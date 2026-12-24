namespace NetLens.Modules.Rules;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>应用平面语义编辑（<see cref="BreakpointEdit"/>）的校验、字段变化与摘要辅助（主文档 §13.3.2 / §13.5.1）。</summary>
internal static class ModificationAppEdit
{
    /// <summary>是否至少设置了一个字段（空字段表示保持原值）。</summary>
    internal static bool HasContent(BreakpointEdit? edit) =>
        edit is not null
        && (edit.Method is not null || edit.Url is not null || edit.Headers is not null || edit.Body is not null);

    /// <summary>把语义编辑转为预览的字段变化列表（无偏移，标记为生成）。</summary>
    internal static List<FieldChange> ToFieldChanges(BreakpointEdit? edit)
    {
        var changes = new List<FieldChange>(4);
        if (edit is null)
        {
            return changes;
        }

        if (edit.Method is not null)
        {
            changes.Add(new FieldChange("http.request.method", "Method", string.Empty, edit.Method, 0, 0, IsGenerated: true));
        }

        if (edit.Url is not null)
        {
            changes.Add(new FieldChange("http.request.uri", "Url", string.Empty, edit.Url, 0, 0, IsGenerated: true));
        }

        if (edit.Headers is not null)
        {
            changes.Add(new FieldChange("http.request.headers", "Headers", string.Empty, edit.Headers, 0, 0, IsGenerated: true));
        }

        if (edit.Body is not null)
        {
            changes.Add(new FieldChange("http.request.body", "Body", string.Empty, edit.Body, 0, 0, IsGenerated: true));
        }

        return changes;
    }

    /// <summary>生成预览摘要文本（不包含头/正文原文，只给字节数）。</summary>
    internal static string Describe(BreakpointEdit? edit)
    {
        if (edit is null)
        {
            return "app edit: none";
        }

        var parts = new List<string>(4);
        if (edit.Method is not null)
        {
            parts.Add("method=" + edit.Method);
        }

        if (edit.Url is not null)
        {
            parts.Add("url=" + edit.Url);
        }

        if (edit.Headers is not null)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"headers={Encoding.UTF8.GetByteCount(edit.Headers)}B"));
        }

        if (edit.Body is not null)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"body={Encoding.UTF8.GetByteCount(edit.Body)}B"));
        }

        return "app edit: " + string.Join(", ", parts);
    }
}
