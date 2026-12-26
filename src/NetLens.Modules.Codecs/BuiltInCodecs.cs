namespace NetLens.Modules.Codecs;

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>内置编解码器集合（M09）：默认方向为解码（编码形式 → 原始字节），参数 <c>encode=true</c> 执行反向编码。</summary>
public static class BuiltInCodecs
{
    /// <summary>全部内置实现（顺序固定）。</summary>
    public static IReadOnlyList<ICodec> All { get; } =
    [
        new HexCodec(),
        new Base64Codec("base64", "Base64", urlSafe: false),
        new Base64Codec("base64url", "Base64URL", urlSafe: true),
        new UrlCodec(),
        new XorCodec(),
        new GzipCodec(),
        new BrotliCodec(),
        new HashCodec(),
        new AesCbcCodec(),
    ];
}

/// <summary>参数读取工具（键不区分大小写）。</summary>
internal static class CodecParameters
{
    public static bool Flag(CodecRequest request, string name)
    {
        if (request.Parameters is null)
        {
            return false;
        }

        foreach (var pair in request.Parameters)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value is "1" or "true" or "True" or "TRUE" or "yes";
            }
        }

        return false;
    }

    public static string? Text(CodecRequest request, string name)
    {
        if (request.Parameters is null)
        {
            return null;
        }

        foreach (var pair in request.Parameters)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    public static byte[]? Hex(CodecRequest request, string name, out string? error)
    {
        error = null;
        var text = Text(request, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(text.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase));
        }
        catch (FormatException)
        {
            error = $"参数 {name} 不是合法 Hex。";
            return null;
        }
    }
}

/// <summary>Hex 编解码（空格分隔的小写十六进制）。</summary>
public sealed class HexCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "hex";

    /// <inheritdoc />
    public string Name => "Hex";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new();

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (CodecParameters.Flag(request, "encode"))
        {
            var text = Encoding.UTF8.GetString(request.Input).Replace(" ", string.Empty, StringComparison.Ordinal);
            try
            {
                return ValueTask.FromResult(CodecResult.Ok(Convert.FromHexString(text)));
            }
            catch (FormatException)
            {
                return ValueTask.FromResult(CodecResult.Fail("输入不是合法 Hex（只能包含 0-9 / a-f 且长度为偶数）。"));
            }
        }

        return ValueTask.FromResult(CodecResult.Ok(Encoding.UTF8.GetBytes(Convert.ToHexStringLower(request.Input))));
    }
}

/// <summary>Base64 / Base64URL 编解码。</summary>
public sealed class Base64Codec : ICodec
{
    private readonly bool _urlSafe;

    /// <summary>构造 Base64 编解码器。</summary>
    public Base64Codec(string id, string name, bool urlSafe)
    {
        Id = id;
        Name = name;
        _urlSafe = urlSafe;
        Capabilities = new CodecCapabilities(PreservesLength: false);
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; }

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            if (CodecParameters.Flag(request, "encode"))
            {
                return ValueTask.FromResult(CodecResult.Ok(Encoding.UTF8.GetBytes(_urlSafe ? Convert.ToBase64String(request.Input).TrimEnd('=').Replace('+', '-').Replace('/', '_') : Convert.ToBase64String(request.Input))));
            }

            var text = Encoding.UTF8.GetString(request.Input).Trim();
            if (_urlSafe)
            {
                text = text.Replace('-', '+').Replace('_', '/');
                var padding = (4 - (text.Length % 4)) % 4;
                text += new string('=', padding);
            }

            return ValueTask.FromResult(CodecResult.Ok(Convert.FromBase64String(text)));
        }
        catch (FormatException)
        {
            return ValueTask.FromResult(CodecResult.Fail($"输入不是合法 {(Id == "base64url" ? "Base64URL" : "Base64")}。"));
        }
    }
}

/// <summary>URL 百分号编解码（UTF-8）。</summary>
public sealed class UrlCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "url";

    /// <inheritdoc />
    public string Name => "URL 百分号编码";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(PreservesLength: false);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(CodecResult.Ok(
            CodecParameters.Flag(request, "encode")
                ? Encoding.UTF8.GetBytes(Uri.EscapeDataString(Encoding.UTF8.GetString(request.Input)))
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(Encoding.UTF8.GetString(request.Input)))));
    }
}

/// <summary>XOR 编解码（参数 <c>key</c> 为 Hex 或文本；默认解码方向与编码相同）。</summary>
public sealed class XorCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "xor";

    /// <inheritdoc />
    public string Name => "XOR";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(NeedsKey: true, PreservesLength: true);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = CodecParameters.Hex(request, "key", out _);
        if (key is null || key.Length == 0)
        {
            var text = CodecParameters.Text(request, "key");
            key = string.IsNullOrEmpty(text) ? null : Encoding.UTF8.GetBytes(text);
        }

        if (key is null || key.Length == 0)
        {
            return ValueTask.FromResult(CodecResult.Fail("XOR 需要非空参数 key（Hex 或文本）。"));
        }

        var output = new byte[request.Input.Length];
        for (var i = 0; i < output.Length; i++)
        {
            output[i] = (byte)(request.Input[i] ^ key[i % key.Length]);
        }

        return ValueTask.FromResult(CodecResult.Ok(output));
    }
}

/// <summary>Gzip 编解码（默认解压；<c>encode=true</c> 压缩）。</summary>
public sealed class GzipCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "gzip";

    /// <inheritdoc />
    public string Name => "Gzip";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(PreservesLength: false);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            if (CodecParameters.Flag(request, "encode"))
            {
                using var output = new MemoryStream();
                using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                {
                    gzip.Write(request.Input);
                }

                return ValueTask.FromResult(CodecResult.Ok(output.ToArray()));
            }

            using var input = new MemoryStream(request.Input);
            using var gzipIn = new GZipStream(input, CompressionMode.Decompress);
            using var decoded = new MemoryStream();
            gzipIn.CopyTo(decoded);
            return ValueTask.FromResult(CodecResult.Ok(decoded.ToArray()));
        }
        catch (InvalidDataException)
        {
            return ValueTask.FromResult(CodecResult.Fail("输入不是合法 Gzip 数据。"));
        }
    }
}

/// <summary>Brotli 编解码（默认解压；<c>encode=true</c> 压缩）。</summary>
public sealed class BrotliCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "brotli";

    /// <inheritdoc />
    public string Name => "Brotli";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(PreservesLength: false);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            if (CodecParameters.Flag(request, "encode"))
            {
                using var output = new MemoryStream();
                using (var brotli = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
                {
                    brotli.Write(request.Input);
                }

                return ValueTask.FromResult(CodecResult.Ok(output.ToArray()));
            }

            using var input = new MemoryStream(request.Input);
            using var brotliIn = new BrotliStream(input, CompressionMode.Decompress);
            using var decoded = new MemoryStream();
            brotliIn.CopyTo(decoded);
            return ValueTask.FromResult(CodecResult.Ok(decoded.ToArray()));
        }
        catch (InvalidDataException)
        {
            return ValueTask.FromResult(CodecResult.Fail("输入不是合法 Brotli 数据。"));
        }
    }
}

/// <summary>哈希（参数 <c>algorithm</c>：sha256 / sha1 / md5；<c>hmac</c> 为 true 时用 <c>key</c>）。</summary>
#pragma warning disable CA5350 // 抓包工具箱需支持对历史数据计算 SHA-1 / MD5 哈希与 HMAC
#pragma warning disable CA5351
public sealed class HashCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "hash";

    /// <inheritdoc />
    public string Name => "哈希";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(NeedsKey: true, PreservesLength: false);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var algorithm = (CodecParameters.Text(request, "algorithm") ?? "sha256").Trim().ToLowerInvariant();
        byte[] digest;
        if (CodecParameters.Flag(request, "hmac"))
        {
            var key = CodecParameters.Hex(request, "key", out _) ?? (CodecParameters.Text(request, "key") is { Length: > 0 } text ? Encoding.UTF8.GetBytes(text) : null);
            if (key is null)
            {
                return ValueTask.FromResult(CodecResult.Fail("HMAC 需要参数 key。"));
            }

            digest = algorithm switch
            {
                "sha256" => HMACSHA256.HashData(key, request.Input),
                "sha1" => HMACSHA1.HashData(key, request.Input),
                "md5" => HMACMD5.HashData(key, request.Input),
                _ => [],
            };
            if (digest.Length == 0)
            {
                return ValueTask.FromResult(CodecResult.Fail($"不支持的算法：{algorithm}（可用 sha256 / sha1 / md5）。"));
            }

            return ValueTask.FromResult(CodecResult.Ok(digest));
        }

        digest = algorithm switch
        {
            "sha256" => SHA256.HashData(request.Input),
            "sha1" => SHA1.HashData(request.Input),
            "md5" => MD5.HashData(request.Input),
            _ => [],
        };
        return digest.Length == 0
            ? ValueTask.FromResult(CodecResult.Fail($"不支持的算法：{algorithm}（可用 sha256 / sha1 / md5）。"))
            : ValueTask.FromResult(CodecResult.Ok(digest));
    }
}
#pragma warning restore CA5351
#pragma warning restore CA5350

/// <summary>AES-CBC/PKCS7 加解密（参数 <c>key</c> / <c>iv</c> 为 Hex；<c>encode=true</c> 加密，默认解密）。</summary>
public sealed class AesCbcCodec : ICodec
{
    /// <inheritdoc />
    public string Id => "aes";

    /// <inheritdoc />
    public string Name => "AES-CBC";

    /// <inheritdoc />
    public CodecCapabilities Capabilities { get; } = new(NeedsKey: true, NeedsIv: true, PreservesLength: false);

    /// <inheritdoc />
    public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = CodecParameters.Hex(request, "key", out var keyError);
        if (keyError is not null)
        {
            return ValueTask.FromResult(CodecResult.Fail(keyError));
        }

        var iv = CodecParameters.Hex(request, "iv", out var ivError);
        if (ivError is not null)
        {
            return ValueTask.FromResult(CodecResult.Fail(ivError));
        }

        if (key is null || key.Length is not (16 or 24 or 32))
        {
            return ValueTask.FromResult(CodecResult.Fail("AES 需要 16 / 24 / 32 字节 key（Hex）。"));
        }

        if (iv is null || iv.Length != 16)
        {
            return ValueTask.FromResult(CodecResult.Fail("AES-CBC 需要 16 字节 iv（Hex）。"));
        }

        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            if (CodecParameters.Flag(request, "encode"))
            {
                using var encryptor = aes.CreateEncryptor();
                return ValueTask.FromResult(CodecResult.Ok(encryptor.TransformFinalBlock(request.Input, 0, request.Input.Length)));
            }

            using var decryptor = aes.CreateDecryptor();
            return ValueTask.FromResult(CodecResult.Ok(decryptor.TransformFinalBlock(request.Input, 0, request.Input.Length)));
        }
        catch (CryptographicException)
        {
            return ValueTask.FromResult(CodecResult.Fail("AES 解密失败：密钥 / IV 不匹配或数据不是合法密文。"));
        }
    }
}

/// <summary>解码预设（常用解码链；全部由内置编解码器组成）。</summary>
public sealed record CodecPreset(string Id, string Name, IReadOnlyList<string> Codecs);

/// <summary>解码预设目录与执行。</summary>
public sealed class DecoderPresetCatalog
{
    private readonly DecoderPipeline _pipeline;

    /// <summary>构造预设目录。</summary>
    public DecoderPresetCatalog(DecoderPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = pipeline;
    }

    /// <summary>内置预设。</summary>
    public static IReadOnlyList<CodecPreset> Presets { get; } =
    [
        new("base64-gzip", "Base64 → Gzip 解压", ["base64", "gzip"]),
        new("base64-brotli", "Base64 → Brotli 解压", ["base64", "brotli"]),
        new("hex-xor", "Hex 文本 → XOR（需 key）", ["xor"]),
    ];

    /// <summary>按预设执行解码链。</summary>
    public Task<CodecResult> RunAsync(string presetId, byte[] input, IReadOnlyDictionary<string, string>? parameters = null, CancellationToken ct = default)
    {
        var preset = Presets.FirstOrDefault(item => string.Equals(item.Id, presetId, StringComparison.OrdinalIgnoreCase))
            ?? throw new FormatException($"未知解码预设：{presetId}。");
        return _pipeline.RunAsync(input, preset.Codecs, parameters, ct);
    }
}

/// <summary>链式解码结果。</summary>
public sealed record ChainStep(string CodecId, int InputLength, int OutputLength, bool IsSuccess);

/// <summary>链式解码 / 重编码（M09）：按顺序执行编解码器，超出步数或输出上限立即中止。</summary>
public sealed class DecoderPipeline
{
    private readonly CodecRegistry _registry;
    private readonly int _maxSteps;
    private readonly int _maxOutputBytes;

    /// <summary>构造流水线。</summary>
    public DecoderPipeline(CodecRegistry? registry = null, int maxSteps = 8, int maxOutputBytes = 64 * 1024 * 1024)
    {
        _registry = registry ?? CodecRegistry.CreateDefault();
        _maxSteps = Math.Max(1, maxSteps);
        _maxOutputBytes = Math.Max(1, maxOutputBytes);
    }

    /// <summary>执行解码链（前一步输出作为后一步输入）。</summary>
    public async Task<CodecResult> RunAsync(
        byte[] input,
        IReadOnlyList<string> codecIds,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(codecIds);
        return await ExecuteAsync(input, codecIds, parameters, encode: false, ct).ConfigureAwait(false);
    }

    /// <summary>按逆序重编码链（decode 的逆操作）。</summary>
    public async Task<CodecResult> ReEncodeAsync(
        byte[] input,
        IReadOnlyList<string> codecIds,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(codecIds);
        return await ExecuteAsync(input, [.. codecIds.Reverse()], parameters, encode: true, ct).ConfigureAwait(false);
    }

    private async Task<CodecResult> ExecuteAsync(
        byte[] input,
        IReadOnlyList<string> codecIds,
        IReadOnlyDictionary<string, string>? parameters,
        bool encode,
        CancellationToken ct)
    {
        if (codecIds.Count == 0)
        {
            return CodecResult.Fail("解码链不能为空。");
        }

        if (codecIds.Count > _maxSteps)
        {
            return CodecResult.Fail($"解码链步数 {codecIds.Count} 超过上限 {_maxSteps}。");
        }

        var current = input;
        foreach (var id in codecIds)
        {
            ct.ThrowIfCancellationRequested();
            var codec = _registry.Find(id);
            if (codec is null)
            {
                return CodecResult.Fail($"未知编解码器：{id}。");
            }

            var request = new CodecRequest(current, WithDirection(parameters, encode));
            var result = await codec.TransformAsync(request, ct).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return CodecResult.Fail($"编解码器 {codec.Id} 失败：{result.Error}");
            }

            if (result.Output.Length > _maxOutputBytes)
            {
                return CodecResult.Fail($"编解码器 {codec.Id} 输出 {result.Output.Length} 字节超过上限 {_maxOutputBytes}。");
            }

            current = result.Output;
        }

        return CodecResult.Ok(current);
    }

    private static Dictionary<string, string> WithDirection(IReadOnlyDictionary<string, string>? parameters, bool encode)
    {
        var copy = parameters is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase);
        copy["encode"] = encode ? "true" : "false";
        return copy;
    }
}
