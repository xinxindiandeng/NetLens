namespace NetLens.Services.WeChat;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.WeChat;

/// <summary>
/// 小程序包门面（Facade）：合规校验 → 调 M23 处理器 → 落 <see cref="IWeChatPackageStore"/>；
/// 只编排不实现算法（解密/解包在模块里），产物只写 <c>{dataRoot}/packages/{id}</c>。
/// </summary>
public sealed class MiniProgramPackageService
{
    /// <summary>读取包内文件的默认上限（1 MB，源码查看场景）。</summary>
    public const int DefaultMaxReadBytes = 1024 * 1024;

    /// <summary>读取包内文件的硬上限（4 MB，防止大文件整块载入内存）。</summary>
    public const int MaxReadBytes = 4 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions ManifestJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly string _dataRoot;
    private readonly IPackageFormatHandler _handler;
    private readonly IWeChatPackageStore _store;
    private readonly IWeChatComplianceGate? _gate;
    private readonly MiniProgramContentCache _cache;

    /// <summary>构造服务。</summary>
    /// <param name="dataRoot">微信数据根目录（<c>data/wechat</c>）。</param>
    /// <param name="handler">包格式处理器（缺省使用 M23 内置实现）。</param>
    /// <param name="store">包记录存储（缺省为该目录下的 JSON 存储）。</param>
    /// <param name="gate">合规门禁（可空，供无 UI 场景使用）。</param>
    /// <param name="cache">文件读取缓存（可空；缺省 32 MB LRU）。</param>
    public MiniProgramPackageService(
        string dataRoot,
        IPackageFormatHandler? handler = null,
        IWeChatPackageStore? store = null,
        IWeChatComplianceGate? gate = null,
        MiniProgramContentCache? cache = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = dataRoot;
        _handler = handler ?? new NetLens.Modules.WeChat.WxapkgFormatHandler();
        _store = store ?? new NetLens.Modules.WeChat.FileWeChatPackageStore(dataRoot);
        _gate = gate;
        _cache = cache ?? new MiniProgramContentCache();
    }

    /// <summary>文件读取缓存（命中 / 占用统计与清理入口，F332）。</summary>
    public MiniProgramContentCache Cache => _cache;

    /// <summary>列出全部已导入的包（未确认授权时返回 <c>WX-2005</c>）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<MiniProgramPackage>> ListAsync(CancellationToken ct)
    {
        EnsureAccepted();
        return _store.ListAsync(ct);
    }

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
        // 导入时已登记的 appid 作为解密默认值（调用方显式传入优先），避免重复输入。
        var effective = options with { AppId = string.IsNullOrWhiteSpace(options.AppId) ? package.AppId : options.AppId };
        var outputDir = Path.Combine(_dataRoot, "packages", packageId);
        await _store.UpsertAsync(package with { Status = MiniProgramPackageStatus.Decrypting, ErrorCode = null }, ct).ConfigureAwait(false);
        try
        {
            var result = await _handler.UnpackAsync(package.SourcePath, outputDir, packageId, effective, profile: null, ct).ConfigureAwait(false);
            _cache.Clear();
            await _store.UpsertAsync(
                package with
                {
                    Status = MiniProgramPackageStatus.Unpacked,
                    AppId = effective.AppId ?? package.AppId,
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

    /// <summary>删除包记录与解包产物（只清 <c>data/wechat</c> 内；包记录不存在抛 <c>WX-2003</c>）。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task DeleteAsync(string packageId, CancellationToken ct)
    {
        EnsureAccepted();
        _ = await _store.GetAsync(packageId, ct).ConfigureAwait(false)
            ?? throw new WxapkgException("WX-2003", $"包记录不存在：{packageId}");
        var directory = Path.Combine(_dataRoot, "packages", packageId);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }

        await _store.DeleteAsync(packageId, ct).ConfigureAwait(false);
        _cache.Clear();
    }

    /// <summary>读取已解包产物的清单（<c>manifest.json</c>）；未解包或记录/清单缺失抛 <c>WX-2003</c>。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramManifest> GetManifestAsync(string packageId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        EnsureAccepted();
        _ = await _store.GetAsync(packageId, ct).ConfigureAwait(false)
            ?? throw new WxapkgException("WX-2003", $"包记录不存在：{packageId}");
        var manifestPath = Path.Combine(_dataRoot, "packages", packageId, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            throw new WxapkgException("WX-2003", $"包尚未解包或产物清单不存在：{packageId}");
        }

        var json = await File.ReadAllTextAsync(manifestPath, ct).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<MiniProgramManifest>(json, ManifestJsonOptions)
                ?? throw new JsonException("清单为空。");
        }
        catch (JsonException)
        {
            throw new WxapkgException("WX-3003", $"产物清单损坏：{packageId}");
        }
    }

    /// <summary>
    /// 读取包内文件内容（只读；仅允许清单中登记的相对路径，越界/穿越按 <c>WX-3004</c> 拒绝）。
    /// 文本按严格 UTF-8 解码；超过上限时截断并置 <see cref="MiniProgramFileContent.Truncated"/>；
    /// 非法 UTF-8 视为二进制（<see cref="MiniProgramFileContent.IsText"/> 为 <c>false</c>）。
    /// </summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="relativePath">包内相对路径。</param>
    /// <param name="maxBytes">最大读取字节数（≤0 用默认 1 MB；上限 4 MB）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramFileContent> ReadFileAsync(string packageId, string relativePath, int maxBytes, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        EnsureAccepted();
        var manifest = await GetManifestAsync(packageId, ct).ConfigureAwait(false);
        var normalized = NetLens.Modules.WeChat.PackagePathGuard.Normalize(relativePath);
        var entry = manifest.Files.Find(item => string.Equals(item.Path, normalized, StringComparison.Ordinal))
            ?? throw new WxapkgException("WX-2003", $"包内文件不存在：{normalized}");
        var outputDir = Path.Combine(_dataRoot, "packages", packageId);
        var fullPath = NetLens.Modules.WeChat.PackagePathGuard.ResolveUnder(outputDir, normalized);
        if (!File.Exists(fullPath))
        {
            throw new WxapkgException("WX-2003", $"产物文件缺失：{normalized}");
        }

        var limit = maxBytes <= 0 ? DefaultMaxReadBytes : Math.Min(maxBytes, MaxReadBytes);
        var cacheKey = $"{packageId}|{normalized}|{entry.Sha256}|{limit}";
        if (_cache.TryGet(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var length = (int)Math.Min(entry.Size, limit);
        var buffer = new byte[length];
        var read = 0;
        await using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            while (read < length)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(read, length - read), ct).ConfigureAwait(false);
                if (count == 0)
                {
                    break;
                }

                read += count;
            }
        }

        var truncated = entry.Size > read;
        var isText = TryDecodeUtf8(buffer.AsSpan(0, read), truncated, out var text);
        var kind = NetLens.Modules.WeChat.WxapkgReader.ClassifyKind(normalized);
        var content = new MiniProgramFileContent(normalized, kind, isText, text, truncated, entry.Size, entry.Sha256);
        _cache.Set(cacheKey, content, read);
        return content;
    }

    /// <summary>读取并解码包内文本文件（F322）：JSON / SourceMap 缩进、WXML 标签缩进、WXSS 块缩进，JS / WXS 原样返回。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="relativePath">包内相对路径。</param>
    /// <param name="maxBytes">最大读取字节数（≤0 用默认 1 MB；上限 4 MB）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramDecodedText> ReadDecodedAsync(string packageId, string relativePath, int maxBytes, CancellationToken ct)
    {
        var content = await ReadFileAsync(packageId, relativePath, maxBytes, ct).ConfigureAwait(false);
        return NetLens.Modules.WeChat.MiniProgramDecoder.Decode(content);
    }

    /// <summary>
    /// 按保留策略清理旧包（F329）：包列表已按修改时间倒序，保留最新的 <see cref="MiniProgramRetentionPolicy.MaxPackages"/> 个，
    /// 其余或早于 <see cref="MiniProgramRetentionPolicy.MaxAgeDays"/> 的一并删除（只清 <c>data/wechat</c> 内产物）；返回被删包标识。
    /// </summary>
    /// <param name="policy">保留策略。</param>
    /// <param name="ct">取消令牌。</param>
    /// <param name="now">判定「超龄」的基准时间（可空 = 当前 UTC 时间；仅供自检/测试注入）。</param>
    public async Task<IReadOnlyList<string>> ApplyRetentionAsync(
        MiniProgramRetentionPolicy policy,
        CancellationToken ct,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        EnsureAccepted();
        var packages = await _store.ListAsync(ct).ConfigureAwait(false);
        var cutoff = policy.MaxAgeDays > 0
            ? (now ?? DateTimeOffset.UtcNow).AddDays(-policy.MaxAgeDays)
            : (DateTimeOffset?)null;
        var deleted = new List<string>();
        for (var index = 0; index < packages.Count; index++)
        {
            var package = packages[index];
            var expired = cutoff is { } threshold && package.ModifiedAt < threshold;
            var overflow = policy.MaxPackages > 0 && index >= policy.MaxPackages;
            if (!expired && !overflow)
            {
                continue;
            }

            await DeleteAsync(package.Id, ct).ConfigureAwait(false);
            deleted.Add(package.Id);
        }

        return deleted;
    }

    private static bool TryDecodeUtf8(ReadOnlySpan<byte> bytes, bool truncated, out string text)
    {
        // 截断可能切在多字节字符中间：最多回退 3 字节再尝试严格解码，避免把文本误判成二进制。
        var maxTrim = truncated ? Math.Min(3, bytes.Length) : 0;
        for (var trim = 0; trim <= maxTrim; trim++)
        {
            try
            {
                text = StrictUtf8.GetString(bytes[..(bytes.Length - trim)]);
                return true;
            }
            catch (DecoderFallbackException)
            {
                // 继续尝试更短的前缀。
            }
        }

        text = string.Empty;
        return false;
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
