namespace NetLens.Kernel.Models;

/// <summary>
/// 载荷导出格式（主文档 §4.8 <c>TextPayloadExporter</c>）：决定单包/流的传输层载荷字节
/// 如何写成文本或原始二进制文件。
/// </summary>
public enum PayloadExportFormat
{
    /// <summary>十六进制转储：每行 16 字节（8 位偏移 + Hex 字节 + ASCII 列），LF 换行。</summary>
    Hex,

    /// <summary>Base64（RFC 4648 标准字母表与填充，每行 76 字符），LF 换行。</summary>
    Base64,

    /// <summary>原始载荷字节（不做任何转换，适合 .bin 等二进制文件）。</summary>
    Raw,

    /// <summary>文本：严格 UTF-8 解码，失败回退 Latin-1，按 UTF-8（无 BOM）写出。</summary>
    Text,
}
