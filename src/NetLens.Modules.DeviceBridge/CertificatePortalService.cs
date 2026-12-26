namespace NetLens.Modules.DeviceBridge;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>证书门户记录（未签名配置骨架，仅用于生成安装入口与说明文本）。</summary>
/// <param name="Platform">目标平台。</param>
/// <param name="FileName">下载文件名。</param>
/// <param name="MediaType">内容类型。</param>
/// <param name="Content">配置包字节（当前为 UTF-8 文本骨架，真实证书与签名尚未接入）。</param>
public sealed record PortalBundle(string Platform, string FileName, string MediaType, byte[] Content);

/// <summary>
/// 证书门户服务（M11）：计算本地证书门户的入口地址与可达端点，按平台生成安装链接与配置包文本骨架。
/// 本地 HTTP 监听、真实 CA 证书导出与 Apple 描述文件签名尚未接入，<see cref="PortalInfo.Note"/> 中如实标注。
/// </summary>
public sealed class CertificatePortalService
{
    private readonly object _sync = new();
    private readonly IClock _clock;
    private PortalInfo? _current;

    /// <summary>构造证书门户服务。</summary>
    /// <param name="clock">时钟（缺省 <see cref="SystemClock.Instance"/>）。</param>
    public CertificatePortalService(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <summary>门户支持的设备平台（按 UI 展示顺序）。</summary>
    public static IReadOnlyList<DevicePlatform> Platforms { get; } =
    [
        DevicePlatform.Ios,
        DevicePlatform.Android,
        DevicePlatform.Windows,
        DevicePlatform.MacOS,
    ];

    /// <summary>最近一次启动结果（未启动为 <c>null</c>）。</summary>
    public PortalInfo? Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    /// <summary>是否已启动门户。</summary>
    public bool IsRunning => Current is { Running: true };

    /// <summary>
    /// 启动门户：解析端口（0 → 默认门户端口 17325）与端点（<see cref="PortalOptions.BindLan"/> 为 false 时仅本机回环）。
    /// 不建立真实 HTTP 监听，只生成入口信息。
    /// </summary>
    /// <param name="options">门户选项（可空，缺省默认）。</param>
    public PortalInfo Start(PortalOptions? options = null)
    {
        var opts = options ?? new PortalOptions();
        if (opts.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "门户端口必须在 0–65535 之间（0 表示自动）。");
        }

        var port = opts.Port == 0 ? LanAddressSelector.DefaultPortalPort : opts.Port;
        var hostName = string.IsNullOrWhiteSpace(opts.HostName) ? "netlens.local" : opts.HostName.Trim();
        var endpoints = opts.BindLan
            ? LanAddressSelector.Select(new PairingOfferOptions(ForWebConsole: true), port)
            : LanAddressSelector.Select(new PairingOfferOptions(HostAddresses: ["127.0.0.1"], ForWebConsole: true), port);
        var baseUrl = $"http://{endpoints[0].Address}:{port}/";
        var info = new PortalInfo(
            true,
            hostName,
            port,
            baseUrl,
            endpoints,
            Platforms,
            Note: "仅生成门户入口与配置包骨架；本地 HTTP 监听与真实证书签名尚未接入。");
        lock (_sync)
        {
            _current = info;
        }

        return info;
    }

    /// <summary>停止门户（标记为未运行，清除当前入口）。</summary>
    /// <returns>停止前的入口；本来未运行时返回 <c>null</c>。</returns>
    public PortalInfo? Stop()
    {
        lock (_sync)
        {
            var previous = _current;
            _current = null;
            return previous;
        }
    }

    /// <summary>生成某平台的安装链接（基于已启动门户的入口地址；未启动时抛 <see cref="InvalidOperationException"/>）。</summary>
    /// <param name="platform">目标平台。</param>
    public string BuildInstallUrl(DevicePlatform platform)
    {
        var current = Current ?? throw new InvalidOperationException("证书门户尚未启动。");
        return $"{current.BaseUrl}install/{Slug(platform)}";
    }

    /// <summary>
    /// 生成某平台的配置包骨架：iOS 为 <c>.mobileconfig</c>（未签名），Android 为 Wi-Fi/代理说明文本，
    /// Windows / macOS 为手动安装指引文本。内容含门户地址与生成时间，不含私钥。
    /// </summary>
    /// <param name="platform">目标平台。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<CertificateBundle> BuildBundleAsync(DevicePlatform platform, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var current = Current;
        var portal = current?.BaseUrl ?? "about:blank";
        var slug = Slug(platform);
        var fileName = platform == DevicePlatform.Ios ? "netlens-ca.mobileconfig" : $"netlens-setup-{slug}.txt";
        var mediaType = platform == DevicePlatform.Ios ? "application/x-apple-aspen-config" : "text/plain";
        var text = new StringBuilder()
            .AppendLine("# NetLens 证书 / 代理安装配置（骨架，未签名）")
            .AppendLine($"platform={slug}")
            .AppendLine($"portal={portal}")
            .AppendLine($"generatedAt={_clock.UtcNow:O}")
            .AppendLine("note=真实 CA 证书与签名尚未接入，本文件仅用于占位与流程验证。")
            .ToString();
        return Task.FromResult(new CertificateBundle(fileName, mediaType, Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>平台短名（用于 URL 与文件名）。</summary>
    /// <param name="platform">平台。</param>
    public static string Slug(DevicePlatform platform) => platform switch
    {
        DevicePlatform.Ios => "ios",
        DevicePlatform.Android => "android",
        DevicePlatform.Windows => "windows",
        DevicePlatform.MacOS => "macos",
        DevicePlatform.Linux => "linux",
        _ => "unknown",
    };
}
