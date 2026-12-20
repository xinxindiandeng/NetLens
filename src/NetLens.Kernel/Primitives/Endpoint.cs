namespace NetLens.Kernel.Primitives;

using System.Net;

/// <summary>IP 地址 + 端口。</summary>
public readonly record struct Endpoint(IPAddress Address, int Port)
{
    /// <inheritdoc />
    public override string ToString() =>
        Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{Address}]:{Port}"
            : $"{Address}:{Port}";
}
