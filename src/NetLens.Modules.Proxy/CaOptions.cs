namespace NetLens.Modules.Proxy;

/// <summary>证书颁发机构配置。</summary>
/// <param name="StoreDir">根证书/私钥落盘目录（空则用 <c>%LOCALAPPDATA%/NetLens/ca</c>）。</param>
/// <param name="CommonName">根证书主题 CN。</param>
/// <param name="RootValidYears">根证书有效期（年）。</param>
/// <param name="HostCertValidDays">主机证书默认有效期（天）。</param>
public sealed record CaOptions(
    string? StoreDir = null,
    string CommonName = "NetLens Root CA",
    int RootValidYears = 5,
    int HostCertValidDays = 365);
