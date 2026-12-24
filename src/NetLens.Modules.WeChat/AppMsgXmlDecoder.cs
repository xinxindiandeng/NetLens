namespace NetLens.Modules.WeChat;

using System.Globalization;
using System.Xml.Linq;

/// <summary>微信 appmsg 载荷（F317）：只保留展示所需的结构化字段。</summary>
/// <param name="Title">标题。</param>
/// <param name="Description">摘要（<c>des</c>）。</param>
/// <param name="Type">appmsg 类型（1 文本 / 3 音乐 / 5 链接 / 6 文件 / 57 引用 等）。</param>
/// <param name="Url">跳转链接。</param>
/// <param name="FileExt">附件扩展名。</param>
/// <param name="TotalBytes">附件总字节数。</param>
/// <param name="ThumbUrl">缩略图地址。</param>
/// <param name="AppName">来源展示名（<c>sourcedisplayname</c>）。</param>
/// <param name="AppId">appmsg 上的 appid 属性（可空）。</param>
/// <param name="SourceName">会话来源（<c>fromusername</c>）。</param>
public sealed record AppMsgPayload(
    string? Title,
    string? Description,
    int Type,
    string? Url,
    string? FileExt,
    long? TotalBytes,
    string? ThumbUrl,
    string? AppName,
    string? AppId,
    string? SourceName);

/// <summary>
/// 微信 appmsg XML 结构解码（F317）：<c>&lt;msg&gt;&lt;appmsg&gt;…</c> 转结构化字段。
/// 只解析调用方给出的明文 XML 文本，不联网、不解密、不解析 DTD（禁外部实体）。
/// </summary>
public static class AppMsgXmlDecoder
{
    /// <summary>输入上限（256 KB）：正常 appmsg 远小于此，超限视为不是 appmsg。</summary>
    public const int MaxInputChars = 256 * 1024;

    /// <summary>解码 appmsg XML；不是 appmsg 或 XML 非法返回 <c>null</c>。</summary>
    /// <param name="xml">明文 XML 文本。</param>
    public static AppMsgPayload? TryDecode(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml) || xml.Length > MaxInputChars)
        {
            return null;
        }

        XDocument document;
        try
        {
            // 显式禁止 DTD 且不接外部解析器：appmsg 不需要 DTD，这样外部实体注入直接判为非法输入。
            var settings = new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var reader = System.Xml.XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var appmsg = document.Descendants("appmsg").FirstOrDefault();
        if (appmsg is null)
        {
            return null;
        }

        return new AppMsgPayload(
            Value(appmsg, "title"),
            Value(appmsg, "des"),
            ParseInt(Value(appmsg, "type")),
            Value(appmsg, "url"),
            Value(appmsg.Element("appattach"), "fileext"),
            ParseLong(Value(appmsg.Element("appattach"), "totallen")),
            Value(appmsg, "thumburl"),
            Value(appmsg, "sourcedisplayname"),
            appmsg.Attribute("appid")?.Value,
            Value(document.Descendants("fromusername").FirstOrDefault(), null));
    }

    private static string? Value(XElement? element, string? name)
    {
        var value = name is null ? element?.Value : element?.Element(name)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    private static long? ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
}
