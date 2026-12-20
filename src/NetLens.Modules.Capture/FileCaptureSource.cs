namespace NetLens.Modules.Capture;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>pcap/pcapng 离线文件抓包源：按文件顺序逐包产出，支持取消。</summary>
public sealed class FileCaptureSource : ICaptureSource
{
    private FileStream? _stream;
    private ImportFormat _format = ImportFormat.Auto;
    private long _packets;
    private long _bytes;

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.File;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => CaptureCapabilities.OfflineFile;

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(options.FilePath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.file.missing_path", "离线抓包必须提供文件路径。"));
        }

        if (!File.Exists(options.FilePath))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "capture.file.not_found", $"抓包文件不存在：{Path.GetFileName(options.FilePath)}"));
        }

        try
        {
            _stream = new FileStream(options.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Permission, "capture.file.open_failed", "无法打开抓包文件。", Hint: "请检查文件权限或是否被其他程序占用。"), ex);
        }

        _format = CaptureFileReader.Detect(_stream);
        if (_format == ImportFormat.Auto)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.file.unsupported", "无法识别的抓包文件格式（仅支持 pcap / pcapng）。"));
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (_stream is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.file.not_open", "抓包源尚未打开。"));
        }

        foreach (var packet in CaptureFileReader.Read(_stream, _format))
        {
            ct.ThrowIfCancellationRequested();
            _packets++;
            _bytes += packet.Data.Length;
            yield return packet;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken ct)
    {
        var stream = Interlocked.Exchange(ref _stream, null);
        if (stream is not null)
        {
            stream.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics() => new(_packets, 0, _bytes, 0);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
