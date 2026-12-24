namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using System.Text.Unicode;
using NetLens.Kernel.Models;

/// <summary>
/// 载荷文本导出器（主文档 §4.8 <c>TextPayloadExporter</c>）：把单包/流的传输层载荷字节按
/// <see cref="PayloadExportFormat"/> 写出，不读写路径、不依赖服务层。
/// </summary>
/// <remarks>
/// 输出约定：文本格式（Hex/Base64）一律 UTF-8 无 BOM、LF 换行；<see cref="PayloadExportFormat.Raw"/> 原样写出字节；
/// <see cref="PayloadExportFormat.Text"/> 严格 UTF-8 解码失败时回退 Latin-1 再按 UTF-8 写出；
/// 传入流始终由调用方持有（<c>leaveOpen: true</c>），本类不关闭流。
/// </remarks>
public static class TextPayloadExporter
{
    /// <summary>Hex 转储每行字节数。</summary>
    public const int HexBytesPerLine = 16;

    /// <summary>Base64 输出每行字符数（76 字符 = 57 字节，末行带填充）。</summary>
    public const int Base64LineLength = 76;

    private const int Base64BytesPerLine = 57;
    private const int HexGroupGapIndex = 8;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>把载荷字节按指定格式写出到 <paramref name="output"/>。</summary>
    /// <param name="payload">载荷字节（可为空；空载荷写出 0 字节）。</param>
    /// <param name="output">目标流（必须可写；由调用方负责释放）。</param>
    /// <param name="format">导出格式。</param>
    /// <param name="ct">取消令牌。</param>
    /// <exception cref="ArgumentException"><paramref name="output"/> 不可写。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> 不是受支持的格式。</exception>
    public static async Task ExportAsync(ReadOnlyMemory<byte> payload, Stream output, PayloadExportFormat format, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("输出流必须可写。", nameof(output));
        }

        switch (format)
        {
            case PayloadExportFormat.Hex:
                await WriteHexAsync(payload, output, ct).ConfigureAwait(false);
                break;
            case PayloadExportFormat.Base64:
                await WriteBase64Async(payload, output, ct).ConfigureAwait(false);
                break;
            case PayloadExportFormat.Raw:
                await output.WriteAsync(payload, ct).ConfigureAwait(false);
                break;
            case PayloadExportFormat.Text:
                await WriteTextAsync(payload, output, ct).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "不支持的载荷导出格式。");
        }
    }

    private static StreamWriter CreateWriter(Stream output) => new(output, Utf8NoBom, 4096, leaveOpen: true);

    private static async Task WriteHexAsync(ReadOnlyMemory<byte> payload, Stream output, CancellationToken ct)
    {
        await using var writer = CreateWriter(output);
        var line = new StringBuilder(96);
        for (var offset = 0; offset < payload.Length; offset += HexBytesPerLine)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(HexBytesPerLine, payload.Length - offset);
            line.Clear();
            line.Append(offset.ToString("x8", CultureInfo.InvariantCulture)).Append("  ");
            for (var i = 0; i < HexBytesPerLine; i++)
            {
                if (i > 0)
                {
                    line.Append(' ');
                    if (i == HexGroupGapIndex)
                    {
                        line.Append(' ');
                    }
                }

                if (i < count)
                {
                    line.Append(payload.Span[offset + i].ToString("x2", CultureInfo.InvariantCulture));
                }
                else
                {
                    line.Append("  ");
                }
            }

            line.Append("  |");
            for (var i = 0; i < count; i++)
            {
                var value = payload.Span[offset + i];
                line.Append(value is >= 0x20 and <= 0x7E ? (char)value : '.');
            }

            line.Append("|\n");
            await writer.WriteAsync(line.ToString().AsMemory(), ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteBase64Async(ReadOnlyMemory<byte> payload, Stream output, CancellationToken ct)
    {
        await using var writer = CreateWriter(output);
        for (var offset = 0; offset < payload.Length; offset += Base64BytesPerLine)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(Base64BytesPerLine, payload.Length - offset);
            var line = Convert.ToBase64String(payload.Span.Slice(offset, count)) + "\n";
            await writer.WriteAsync(line.AsMemory(), ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteTextAsync(ReadOnlyMemory<byte> payload, Stream output, CancellationToken ct)
    {
        if (Utf8.IsValid(payload.Span))
        {
            await output.WriteAsync(payload, ct).ConfigureAwait(false);
            return;
        }

        var text = Encoding.Latin1.GetString(payload.Span);
        await output.WriteAsync(Utf8NoBom.GetBytes(text), ct).ConfigureAwait(false);
    }
}
