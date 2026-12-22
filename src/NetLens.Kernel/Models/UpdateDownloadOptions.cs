namespace NetLens.Kernel.Models;

/// <summary>下载选项（主文档 §3.8.1）。</summary>
/// <param name="AllowResume">是否允许断点续传（默认是）。</param>
/// <param name="UseDelta">是否优先使用增量包（默认是）。</param>
/// <param name="MaxParallelChunks">最大并行分片数（默认 1）。</param>
/// <param name="MaxBytesPerSecond">限速（字节/秒，可空）。</param>
/// <param name="UseSystemProxy">是否使用系统代理（默认是）。</param>
/// <param name="BufferBytes">缓冲区字节数（默认 65536）。</param>
public sealed record UpdateDownloadOptions(
    bool AllowResume = true,
    bool UseDelta = true,
    int MaxParallelChunks = 1,
    long? MaxBytesPerSecond = null,
    bool UseSystemProxy = true,
    int BufferBytes = 65536);
