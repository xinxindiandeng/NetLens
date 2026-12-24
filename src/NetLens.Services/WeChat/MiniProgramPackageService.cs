namespace NetLens.Services.WeChat;

using System.Security.Cryptography;
using System.Text.Json;
using NetLens.Kernel.WeChat;

/// <summary>
/// 小程序包门面（Facade）：合规校验 → 调 M23 处理器 → 落 <see cref="IWeChatPackageStore"/>；
/// 只编排不实现算法（解密/解包在模块里），产物只写 <c>{dataRoot}/packages/{id}</c>。
/// </summary>
public sealed class MiniProgramPackageService
{
    private readonly string _dataRoot;
    private readonly IPackageFormatHandler _handler;
    private readonly IWeChatPackageStore _store;
    private readonly IWeChatComplianceGate? _gate;

    /// <summary>构造服务。</summary>
    /// <param name="dataRoot">微信数据根目录（<c>data/wechat</c>）。</param>
    /// <param name="handler">包格式处理器（缺省使用 M23 内置实现）。</param>
    /// <param name="store">包记录存储（缺省为该目录下的 JSON 存储）。</param>
    /// <param name="gate">合规门禁（可空，供无 UI 场景使用）。</param>
    public MiniProgramPackageService(
        string dataRoot,
        IPackageFormatHandler? handler = null,
        IWeChatPackageStore? store = null,
        IWeChatComplianceGate? gate = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = dataRoot;
        _handler = handler ?? new NetLens.Modules.WeChat.WxapkgFormatHandler();
        _store = store ?? new NetLens.Modules.WeChat.FileWeChatPackageStore(dataRoot);
        _gate = gate;
    }

    /// <summary>列出全部已导入的包。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<MiniProgramPackage>> ListAsync(CancellationToken ct) => _store.ListAsync(ct);

    /// <summary>导入（只探测格式，不解包）。</summary>
    /// <param name="path">源包路径。</param>
    /// <param name="appId">显式 appid（可空，加密包必需）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramPackage> ImportAsync(string path, string? appId, CancellationToken ct)
    {
        EnsureAccepted();
        if (!File.Exists(path))
        {
            throw new WxapkgException("WX-2003", $"包文件不存在：{path}");
        }

        var fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        var head = new byte[64];
        int read;
        await using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            read = await stream.ReadAsync(head, ct).ConfigureAwait(false);
        }

        var format = _handler.Detect(head.AsSpan(0, read), fullPath);
        var package = new MiniProgramPackage(
            Id: Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fullPath)))[..16],
            SourcePath: fullPath,
            SourceKind: "manual",
            Format: format,
            SizeBytes: info.Length,
            ModifiedAt: info.LastWriteTimeUtc,
            Status: format == WxapkgFormatKind.Unknown ? MiniProgramPackageStatus.Unsupported : MiniProgramPackageStatus.Discovered,
            AppId: appId,
            DisplayName: Path.GetFileNameWithoutExtension(fullPath));
        await _store.UpsertAsync(package, ct).ConfigureAwait(false);
        return package;
    }

    /// <summary>解密（如需）+ 解包。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="options">解包选项。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<UnpackResult> UnpackAsync(string packageId, UnpackOptions options, CancellationToken ct)
    {
        EnsureAccepted();
        var package = await _store.GetAsync(packageId, ct).ConfigureAwait(false)
            ?? throw new WxapkgException("WX-2003", $"包记录不存在：{packageId}");
        var outputDir = Path.Combine(_dataRoot, "packages", packageId);
        await _store.UpsertAsync(package with { Status = MiniProgramPackageStatus.Decrypting, ErrorCode = null }, ct).ConfigureAwait(false);
        try
        {
            var result = await _handler.UnpackAsync(package.SourcePath, outputDir, packageId, options, profile: null, ct).ConfigureAwait(false);
            await _store.UpsertAsync(
                package with
                {
                    Status = MiniProgramPackageStatus.Unpacked,
                    AppId = options.AppId ?? package.AppId,
                    OutputDir = result.OutputDir,
                    FileCount = result.FileCount,
                    ErrorCode = null,
                },
                ct).ConfigureAwait(false);
            return result;
        }
        catch (WxapkgException ex)
        {
            await _store.UpsertAsync(package with { Status = MiniProgramPackageStatus.Failed, ErrorCode = ex.Code }, ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>删除包记录与解包产物（只清 <c>data/wechat</c> 内）。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task DeleteAsync(string packageId, CancellationToken ct)
    {
        EnsureAccepted();
        var directory = Path.Combine(_dataRoot, "packages", packageId);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        await _store.DeleteAsync(packageId, ct).ConfigureAwait(false);
    }

    private void EnsureAccepted()
    {
        if (_gate is { IsAccepted: false })
        {
            throw new WxapkgException("WX-2005", "尚未确认授权：仅可处理本人设备/账号或已获授权的包。");
        }
    }
}

/// <summary>合规门禁实现：把确认状态写入 <c>{dataRoot}/consent.json</c>。</summary>
public sealed class FileWeChatComplianceGate : IWeChatComplianceGate
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _file;

    /// <summary>构造门禁。</summary>
    /// <param name="dataRoot">微信数据根目录。</param>
    public FileWeChatComplianceGate(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        Directory.CreateDirectory(dataRoot);
        _file = Path.Combine(dataRoot, "consent.json");
        IsAccepted = File.Exists(_file);
    }

    /// <inheritdoc />
    public bool IsAccepted { get; private set; }

    /// <inheritdoc />
    public async Task AcceptAsync(CancellationToken ct)
    {
        await File.WriteAllTextAsync(
            _file,
            JsonSerializer.Serialize(new ConsentRecord(true, DateTimeOffset.UtcNow), JsonOptions),
            ct).ConfigureAwait(false);
        IsAccepted = true;
    }

    /// <inheritdoc />
    public Task RevokeAsync(CancellationToken ct)
    {
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }

        IsAccepted = false;
        return Task.CompletedTask;
    }

    private sealed record ConsentRecord(bool Accepted, DateTimeOffset AcceptedAt);
}
