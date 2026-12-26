namespace NetLens.Modules.DeviceBridge;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>配对服务选项。</summary>
/// <param name="TokenLifetime">配对令牌有效期（默认 10 分钟）。</param>
/// <param name="MaxPaired">已配对设备上限（默认 32）。</param>
/// <param name="RequireApproval">兑换时是否需要用户确认（预留，当前由调用方在兑换前确认）。</param>
public sealed record PairingOptions(TimeSpan? TokenLifetime = null, int MaxPaired = 32, bool RequireApproval = true)
{
    /// <summary>生效的令牌有效期（缺省 10 分钟）。</summary>
    public TimeSpan EffectiveTokenLifetime => TokenLifetime ?? TimeSpan.FromMinutes(10);
}

/// <summary>
/// 设备配对服务（M11）：生成配对邀请（随机令牌 + 二维码载荷 + 局域网端点，令牌默认 10 分钟过期）、
/// 兑换令牌登记设备、列出与吊销已配对设备（上限 32 台）。纯内存实现，线程安全；不记录令牌日志。
/// </summary>
public sealed class DevicePairingService : IDevicePairing
{
    private readonly object _sync = new();
    private readonly Dictionary<string, OfferEntry> _offers = new(StringComparer.Ordinal);
    private readonly List<PairedDevice> _paired = [];
    private readonly IClock _clock;
    private readonly PairingOptions _options;
    private readonly int _portalPort;

    /// <summary>由时钟、选项与门户端口构造。</summary>
    /// <param name="clock">时钟（缺省 <see cref="SystemClock.Instance"/>）。</param>
    /// <param name="options">配对选项（缺省默认选项）。</param>
    /// <param name="portalPort">证书门户 / 配对页面端口（缺省 <see cref="LanAddressSelector.DefaultPortalPort"/>）。</param>
    public DevicePairingService(IClock? clock = null, PairingOptions? options = null, int portalPort = LanAddressSelector.DefaultPortalPort)
    {
        if (options is { MaxPaired: <= 0 })
        {
            throw new ArgumentOutOfRangeException(nameof(options), "已配对设备上限必须大于 0。");
        }

        _clock = clock ?? SystemClock.Instance;
        _options = options ?? new PairingOptions();
        _portalPort = portalPort is > 0 and <= 65535
            ? portalPort
            : throw new ArgumentOutOfRangeException(nameof(portalPort), "门户端口必须在 1–65535 之间。");
    }

    /// <summary>当前未过期的配对邀请数量（用于诊断与测试）。</summary>
    public int PendingOfferCount
    {
        get
        {
            lock (_sync)
            {
                PurgeExpired(_clock.UtcNow);
                return _offers.Count;
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<PairingOffer> CreateOfferAsync(PairingOfferOptions? options, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.UtcNow;
        var offerId = Guid.NewGuid();
        var token = CreateToken();
        var endpoints = LanAddressSelector.Select(options, _portalPort);
        var portalUrl = BuildPortalUrl(options, endpoints, token);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["v"] = 1,
            ["offerId"] = offerId.ToString("N"),
            ["token"] = token,
            ["portal"] = portalUrl,
            ["expiresAt"] = now.Add(_options.EffectiveTokenLifetime).ToUnixTimeSeconds(),
            ["endpoints"] = endpoints.Select(endpoint => $"{endpoint.Address}:{endpoint.Port}").ToArray(),
        });
        var offer = new PairingOffer(
            offerId,
            token,
            payload,
            endpoints,
            ComputeFingerprint(offerId, token),
            now.Add(_options.EffectiveTokenLifetime),
            portalUrl);

        lock (_sync)
        {
            PurgeExpired(now);
            _offers[token] = new OfferEntry(offer, now);
        }

        return ValueTask.FromResult(offer);
    }

    /// <inheritdoc />
    public ValueTask<Result<PairedDevice>> RedeemAsync(string token, DeviceRegistration registration, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(registration);
        var trimmed = token?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return ValueTask.FromResult(Result<PairedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "device.pairing_token_required", "配对令牌不能为空。")));
        }

        var name = registration.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return ValueTask.FromResult(Result<PairedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_name", "设备名称不能为空。")));
        }

        var now = _clock.UtcNow;
        lock (_sync)
        {
            if (!_offers.TryGetValue(trimmed, out var entry))
            {
                return ValueTask.FromResult(Result<PairedDevice>.Failure(new ErrorInfo(ErrorKind.NotFound, "device.pairing_invalid", "配对令牌无效或已被使用。")));
            }

            if (entry.Offer.ExpiresAt <= now)
            {
                _offers.Remove(trimmed);
                return ValueTask.FromResult(Result<PairedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "device.pairing_expired", "配对令牌已过期，请重新生成配对二维码。")));
            }

            if (_paired.Count >= _options.MaxPaired)
            {
                return ValueTask.FromResult(Result<PairedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "device.pairing_limit", $"已配对设备达到上限 {_options.MaxPaired} 台，请先吊销不需要的设备。")));
            }

            _offers.Remove(trimmed);
            var paired = new PairedDevice(
                Guid.NewGuid(),
                name,
                registration.Platform,
                string.IsNullOrWhiteSpace(registration.Model) ? null : registration.Model.Trim(),
                now,
                now);
            _paired.Add(paired);
            return ValueTask.FromResult(Result<PairedDevice>.Success(paired));
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<PairedDevice>> ListPairedAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            IReadOnlyList<PairedDevice> snapshot = [.. _paired.OrderBy(device => device.PairedAt).ThenBy(device => device.Id)];
            return ValueTask.FromResult(snapshot);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> RevokeAsync(Guid deviceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var index = _paired.FindIndex(device => device.Id == deviceId);
            if (index < 0)
            {
                return ValueTask.FromResult(false);
            }

            _paired.RemoveAt(index);
            return ValueTask.FromResult(true);
        }
    }

    private void PurgeExpired(DateTimeOffset now)
    {
        if (_offers.Count == 0)
        {
            return;
        }

        List<string>? expired = null;
        foreach (var (token, entry) in _offers)
        {
            if (entry.Offer.ExpiresAt <= now)
            {
                (expired ??= []).Add(token);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var token in expired)
        {
            _offers.Remove(token);
        }
    }

    private static string CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string ComputeFingerprint(Guid offerId, string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{offerId:N}:{token}"));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildPortalUrl(PairingOfferOptions? options, IReadOnlyList<LanEndpoint> endpoints, string token)
    {
        var first = endpoints[0];
        return options?.ForVpnTunnel == true
            ? $"netlens://tunnel?host={first.Address}&port={first.Port}&token={token}"
            : $"http://{first.Address}:{first.Port}/pair?token={token}";
    }

    private sealed record OfferEntry(PairingOffer Offer, DateTimeOffset CreatedAt);
}
