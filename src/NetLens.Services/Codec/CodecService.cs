namespace NetLens.Services.Codec;

using System.Globalization;
using NetLens.Modules.Codecs;
using NetLens.Services.Toolbox;
using NetLens.Services.Values;

/// <summary>链式解码中的单步结果（只含元数据与输出，不落日志）。</summary>
/// <param name="CodecId">解码器标识。</param>
/// <param name="Output">本步输出文本。</param>
/// <param name="InputLength">本步输入字符数。</param>
/// <param name="OutputLength">本步输出字符数。</param>
public sealed record CodecStep(string CodecId, string Output, int InputLength, int OutputLength);

/// <summary>链式解码结果：最终输出与逐步记录。</summary>
/// <param name="FinalOutput">最后一步输出（空链时为原输入）。</param>
/// <param name="Steps">按执行顺序的步骤记录。</param>
public sealed record CodecChainResult(string FinalOutput, IReadOnlyList<CodecStep> Steps);

/// <summary>解码器元数据（服务层视图，应用层不直接引用工具箱模块类型）。</summary>
/// <param name="Id">解码器标识。</param>
/// <param name="Name">展示名称。</param>
/// <param name="Description">说明。</param>
/// <param name="CanEncode">是否支持编码。</param>
/// <param name="CanDecode">是否支持解码。</param>
public sealed record DecoderInfo(string Id, string Name, string Description, bool CanEncode, bool CanDecode);

/// <summary>
/// 编解码服务（主文档 §5 <c>CodecService</c>）：包装内置可逆编解码器目录、链式解码与行级 Diff；
/// 全部本地纯计算（不联网、不执行脚本），输入非法抛 <see cref="FormatException"/>（中文原因，由用例映射为校验失败）。
/// </summary>
public sealed class CodecService
{
    /// <summary>
    /// 字符集检测解码器标识：该解码器由本服务提供（模块间零互引，<c>Modules.Toolbox</c> 无法引用 <c>Modules.Codecs</c>），
    /// 其余解码器来自 <see cref="DecoderCatalog"/>。
    /// </summary>
    private const string CharsetCodecId = "charset";

    private readonly IReadOnlyList<DecoderInfo> _codecs;

    /// <summary>构造编解码服务（按当前内置目录建立实例快照，并追加字符集检测解码器）。</summary>
    public CodecService()
    {
        _codecs =
        [
            .. DecoderCatalog.All.Select(decoder => new DecoderInfo(decoder.Id, decoder.Name, decoder.Description, decoder.CanEncode, decoder.CanDecode)),
            new DecoderInfo(
                CharsetCodecId,
                "字符集检测",
                "十六进制字节 → 按检测结果解码（BOM / 严格 UTF-8 / ASCII / UTF-16 启发 / Latin1 回退），输出「编码名 · 文本」",
                CanEncode: false,
                CanDecode: true),
        ];
    }

    /// <summary>列出全部内置编解码器（顺序即界面展示顺序）。</summary>
    public IReadOnlyList<DecoderInfo> ListCodecs() => _codecs;

    /// <summary>执行单次解码（编码形式 → 文本）。</summary>
    /// <param name="codecId">编解码器标识（见 <see cref="ListCodecs"/>）。</param>
    /// <param name="input">输入内容。</param>
    public string Decode(string codecId, string input)
    {
        var codec = Resolve(codecId);
        return codec.Id == CharsetCodecId ? DecodeCharset(input) : DecoderTestBench.Decode(codec.Id, input);
    }

    /// <summary>执行单次编码（文本 → 编码形式）。</summary>
    /// <param name="codecId">编解码器标识（见 <see cref="ListCodecs"/>）。</param>
    /// <param name="input">输入内容。</param>
    public string Encode(string codecId, string input)
    {
        var codec = Resolve(codecId);
        if (!codec.CanEncode)
        {
            throw new FormatException($"「{codec.Name}」只支持解码方向（十六进制字节 → 文本）。");
        }

        return DecoderTestBench.Encode(codec.Id, input);
    }

    /// <summary>按指定方向执行单次重编码。</summary>
    /// <param name="codecId">编解码器标识。</param>
    /// <param name="input">输入内容。</param>
    /// <param name="encode"><c>true</c> 编码，<c>false</c> 解码。</param>
    public string ReEncode(string codecId, string input, bool encode) =>
        encode ? Encode(codecId, input) : Decode(codecId, input);

    /// <summary>
    /// 链式解码：按顺序对当前文本应用解码器（前一步输出作为后一步输入），记录每步字符数；
    /// 任一环节未知解码器或输入非法即抛 <see cref="FormatException"/>，错误消息标明环节序号与解码器。
    /// </summary>
    /// <param name="codecIds">解码器标识序列（至少一个）。</param>
    /// <param name="input">初始输入文本。</param>
    public CodecChainResult DecodeChain(IReadOnlyList<string> codecIds, string input)
    {
        ArgumentNullException.ThrowIfNull(codecIds);
        if (codecIds.Count == 0)
        {
            throw new FormatException("请至少选择一个解码器。");
        }

        var current = input ?? string.Empty;
        var steps = new List<CodecStep>(codecIds.Count);
        for (var i = 0; i < codecIds.Count; i++)
        {
            var codecId = codecIds[i] ?? string.Empty;
            string output;
            try
            {
                output = Decode(codecId, current);
            }
            catch (FormatException ex)
            {
                throw new FormatException($"第 {i + 1} 步（{codecId}）失败：{ex.Message}");
            }

            steps.Add(new CodecStep(codecId, output, current.Length, output.Length));
            current = output;
        }

        return new CodecChainResult(current, steps);
    }

#pragma warning disable CA1822 // 服务契约要求实例入口；Diff 无实例状态，委托静态行差异算法。
    /// <summary>按行比对两侧文本（解码结果/载荷文本对比）。</summary>
    /// <param name="left">左侧文本。</param>
    /// <param name="right">右侧文本。</param>
    public LineDiff.DiffResult Diff(string? left, string? right) => LineDiff.Compare(left, right);
#pragma warning restore CA1822

    /// <summary>内置编解码器数量（诊断/状态文本用）。</summary>
    public int CodecCount => _codecs.Count;

    /// <summary>按标识查找编解码器；未找到返回 <c>null</c>。</summary>
    /// <param name="codecId">编解码器标识。</param>
    public DecoderInfo? Find(string codecId)
    {
        if (string.IsNullOrWhiteSpace(codecId))
        {
            return null;
        }

        var trimmed = codecId.Trim();
        foreach (var codec in _codecs)
        {
            if (string.Equals(codec.Id, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return codec;
            }
        }

        return null;
    }

    /// <summary>凭据/参数说明摘要：列出启用的编解码器（稳定格式，供诊断/CLI 展示）。</summary>
    public string Describe()
    {
        var names = string.Join(", ", _codecs.Select(static codec => codec.Id));
        return string.Create(CultureInfo.InvariantCulture, $"{_codecs.Count} 个编解码器：{names}");
    }

    /// <summary>字符集检测解码：十六进制字节 → 检测编码 → 按检测结果解码（Latin1 回退不抛异常）。</summary>
    /// <param name="input">十六进制文本（允许空格 / 冒号 / <c>0x</c> 前缀）。</param>
    private static string DecodeCharset(string input)
    {
        var bytes = PacketValueReader.ParsePacket(input);
        if (bytes.Length == 0)
        {
            throw new FormatException("请先输入要检测的十六进制字节。");
        }

        var text = CharsetDetector.DecodeToString(bytes, out var detected);
        var bom = detected.HasBom ? "（含 BOM）" : string.Empty;
        return $"{detected.EncodingName}{bom} · {text}";
    }

    private DecoderInfo Resolve(string codecId) =>
        Find(codecId) ?? throw new FormatException($"未知解码器：{codecId}。");
}
