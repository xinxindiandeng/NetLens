namespace NetLens.Modules.Tunnel;

using System.Net;

/// <summary>
/// 虚拟 DNS 解析器（M10）：把域名映射到隧道网段内的合成地址（默认 198.18.0.0/15 基准），
/// 不访问真实 DNS；支持精确域与 <c>*.example.com</c> 通配映射。
/// </summary>
public sealed class VirtualDnsResolver
{
    private readonly object _sync = new();
    private readonly Dictionary<string, IPAddress> _forward = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<IPAddress, string> _reverse = [];
    private IPAddress _next;
    private int _allocated;

    /// <summary>构造虚拟 DNS 解析器。</summary>
    /// <param name="baseAddress">合成地址起点（默认 198.18.0.1，位于基准测试网段）。</param>
    /// <param name="ttl">记录 TTL（默认 60 秒）。</param>
    public VirtualDnsResolver(IPAddress? baseAddress = null, TimeSpan? ttl = null)
    {
        _next = baseAddress ?? IPAddress.Parse("198.18.0.1");
        Ttl = ttl ?? TimeSpan.FromSeconds(60);
    }

    /// <summary>记录 TTL。</summary>
    public TimeSpan Ttl { get; }

    /// <summary>当前已分配映射数。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _forward.Count;
            }
        }
    }

    /// <summary>为域名分配 / 返回合成地址；已有映射直接返回（不重复分配）。</summary>
    public IPAddress AddMapping(string domain, string? realHost = null)
    {
        var normalized = Normalize(domain);
        lock (_sync)
        {
            if (_forward.TryGetValue(normalized, out var existing))
            {
                return existing;
            }

            var address = NextAddress();
            _forward[normalized] = address;
            _reverse[address] = normalized;
            return address;
        }
    }

    /// <summary>解析域名为合成地址；未命中（或通配尾段未命中）返回 <c>null</c>。</summary>
    public IPAddress? Resolve(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return null;
        }

        var normalized = Normalize(domain);
        lock (_sync)
        {
            if (_forward.TryGetValue(normalized, out var exact))
            {
                return exact;
            }

            // 通配：从最左标签逐级去掉后按 *.suffix 查（如 a.b.example.com → *.b.example.com → *.example.com）。
            var dot = normalized.IndexOf('.', StringComparison.Ordinal);
            while (dot > 0 && dot < normalized.Length - 1)
            {
                if (_forward.TryGetValue("*." + normalized[(dot + 1)..], out var wildcard))
                {
                    return wildcard;
                }

                dot = normalized.IndexOf('.', dot + 1);
            }

            return null;
        }
    }

    /// <summary>反向查域名。</summary>
    public bool TryGetDomain(IPAddress address, out string? domain)
    {
        lock (_sync)
        {
            if (_reverse.TryGetValue(address, out var found))
            {
                domain = found;
                return true;
            }
        }

        domain = null;
        return false;
    }

    /// <summary>清空全部映射（保留基准地址）。</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _forward.Clear();
            _reverse.Clear();
            _allocated = 0;
        }
    }

    private IPAddress NextAddress()
    {
        var bytes = _next.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return _next;
        }

        var value = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
        value += (uint)_allocated;
        _allocated++;
        if (_allocated > 65534)
        {
            _allocated = 0;
        }

        return new IPAddress([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
    }

    private static string Normalize(string domain) => domain.Trim().TrimEnd('.').ToLowerInvariant();
}
