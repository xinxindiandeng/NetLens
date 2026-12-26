namespace NetLens.Kernel.Models;

/// <summary>编解码器能力声明（M09）。</summary>
/// <param name="NeedsKey">是否需要密钥参数。</param>
/// <param name="NeedsIv">是否需要 IV / Nonce 参数。</param>
/// <param name="Streaming">是否支持流式处理。</param>
/// <param name="PreservesLength">转换前后长度是否保持不变（如 XOR）。</param>
public sealed record CodecCapabilities(
    bool NeedsKey = false,
    bool NeedsIv = false,
    bool Streaming = false,
    bool PreservesLength = true);

/// <summary>编解码请求：输入字节 + 可选参数（key / iv / mode / level 等）。</summary>
/// <param name="Input">输入字节。</param>
/// <param name="Parameters">参数表（键不区分大小写；缺省空）。</param>
public sealed record CodecRequest(
    byte[] Input,
    IReadOnlyDictionary<string, string>? Parameters = null);

/// <summary>编解码结果：成功时输出字节；失败时带中文原因。</summary>
/// <param name="Output">输出字节（失败为空）。</param>
/// <param name="Error">失败原因（成功为 <c>null</c>）。</param>
public sealed record CodecResult(byte[] Output, string? Error = null)
{
    /// <summary>是否成功。</summary>
    public bool IsSuccess => Error is null;

    /// <summary>成功结果。</summary>
    public static CodecResult Ok(byte[] output) => new(output);

    /// <summary>失败结果。</summary>
    public static CodecResult Fail(string error) => new([], error);
}

/// <summary>编解码器契约（M09）：每个实现封装一种字节变换（编码 / 解码 / 加解密 / 压缩 / 哈希）。</summary>
public interface ICodec
{
    /// <summary>稳定标识（不区分大小写）。</summary>
    string Id { get; }

    /// <summary>展示名称。</summary>
    string Name { get; }

    /// <summary>能力声明。</summary>
    CodecCapabilities Capabilities { get; }

    /// <summary>执行一次转换；参数缺失或输入非法时返回带中文原因的失败结果，不抛异常。</summary>
    ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default);
}
