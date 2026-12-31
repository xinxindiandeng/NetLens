namespace NetLens.Modules.Proxy;

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 证书颁发机构（最小实现）：首次使用生成自签名根 CA（RSA 2048 / SHA-256 / KeyCertSign）并落盘为 PFX，
/// 用根 CA 为主机签发带 SAN 的服务器证书；不导出私钥，系统信任库安装仅在 Windows 上尝试。
/// </summary>
public sealed class CertificateAuthority : ICertificateAuthority, IDisposable
{
    private const string RootFileName = "root.pfx";
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    private readonly CaOptions _options;
    private readonly string _storeDir;
    private readonly object _gate = new();
    private X509Certificate2? _root;

    /// <summary>构造证书颁发机构。</summary>
    /// <param name="options">配置（空则使用默认存储目录与默认 CN/有效期）。</param>
    public CertificateAuthority(CaOptions? options = null)
    {
        _options = options ?? new CaOptions();
        if (string.IsNullOrWhiteSpace(_options.CommonName))
        {
            throw new ArgumentException("根证书 CommonName 不能为空。", nameof(options));
        }

        if (_options.RootValidYears is < 1 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "根证书有效期必须在 1–30 年之间。");
        }

        if (_options.HostCertValidDays is < 1 or > 3650)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "主机证书有效期必须在 1–3650 天之间。");
        }

        _storeDir = ResolveStoreDir(_options.StoreDir);
    }

    /// <summary>根证书落盘目录（绝对路径）。</summary>
    public string StoreDir => _storeDir;

    /// <inheritdoc />
    public Task<X509Certificate2> EnsureRootAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(EnsureRoot());
    }

    /// <inheritdoc />
    public X509Certificate2 IssueHostCertificate(string host, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("主机名不能为空。", nameof(host));
        }

        var normalized = host.Trim();
        if (normalized.Length > 253)
        {
            throw new ArgumentException("主机名过长（最多 253 字符）。", nameof(host));
        }

        if (notAfter <= notBefore)
        {
            throw new ArgumentException("证书过期时间必须晚于生效时间。", nameof(notAfter));
        }

        var root = EnsureRoot();
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={normalized}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid(ServerAuthOid, "Server Authentication")],
            critical: false));
        var san = new SubjectAlternativeNameBuilder();
        if (IPAddress.TryParse(normalized, out var address))
        {
            san.AddIpAddress(address);
        }
        else
        {
            san.AddDnsName(normalized);
        }

        request.CertificateExtensions.Add(san.Build());

        var serial = new byte[16];
        RandomNumberGenerator.Fill(serial);
        serial[0] = (byte)((serial[0] & 0x7F) | 0x40);

        using var issued = request.Create(root, StartNotBefore(notBefore, root), notAfter.UtcDateTime, serial);
        using var withKey = issued.CopyWithPrivateKey(rsa);
        var pfx = withKey.Export(X509ContentType.Pfx);
        // Windows SChannel 不支持临时密钥做服务端 TLS（报「平台不支持临时密钥」），故主机证书落盘到用户密钥容器；
        // 主机证书按主机缓存（见 MitmTlsAuthenticator），容器数量与主机数同阶。
        var flags = OperatingSystem.IsWindows()
            ? X509KeyStorageFlags.Exportable
            : X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable;
        return X509CertificateLoader.LoadPkcs12(pfx, password: null, flags);
    }

    /// <summary>
    /// 签发起点不能早于根证书的 NotBefore（API 会拒绝）：时钟回拨、跨机导入旧根证书或测试固定时钟时，
    /// 请求时间可能更早，取较晚者。
    /// </summary>
    private static DateTime StartNotBefore(DateTimeOffset notBefore, X509Certificate2 root)
    {
        var rootStart = root.NotBefore.ToUniversalTime();
        return notBefore.UtcDateTime > rootStart ? notBefore.UtcDateTime : rootStart;
    }

    /// <inheritdoc />
    public Task<CertificateInstallResult> InstallRootAsync(bool machineScope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var root = EnsureRoot();
        var thumbprint = root.Thumbprint;
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(new CertificateInstallResult(
                false,
                machineScope,
                thumbprint,
                "当前平台不支持自动安装根证书：请手动导入导出的 root.pem。"));
        }

        try
        {
            using var publicCert = X509CertificateLoader.LoadCertificate(root.Export(X509ContentType.Cert));
            var location = machineScope ? StoreLocation.LocalMachine : StoreLocation.CurrentUser;
            using var store = new X509Store(StoreName.Root, location);
            store.Open(OpenFlags.ReadWrite);
            var existing = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
            if (existing.Count == 0)
            {
                store.Add(publicCert);
            }

            return Task.FromResult(new CertificateInstallResult(true, machineScope, thumbprint, "根证书已安装到系统信任库。"));
        }
        catch (CryptographicException ex)
        {
            return Task.FromResult(new CertificateInstallResult(
                false,
                machineScope,
                thumbprint,
                $"安装根证书失败（本机范围可能需要管理员权限）：{ex.Message}"));
        }
        catch (UnauthorizedAccessException ex)
        {
            return Task.FromResult(new CertificateInstallResult(
                false,
                machineScope,
                thumbprint,
                $"安装根证书被拒绝（需要管理员权限）：{ex.Message}"));
        }
    }

    /// <inheritdoc />
    public bool IsRootTrusted()
    {
        var root = EnsureRoot();
        var thumbprint = root.Thumbprint;
        if (string.IsNullOrEmpty(thumbprint))
        {
            return false;
        }

        return IsInStore(StoreLocation.CurrentUser, thumbprint) || IsInStore(StoreLocation.LocalMachine, thumbprint);
    }

    /// <inheritdoc />
    public string ExportRootPem() => EnsureRoot().ExportCertificatePem();

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _root?.Dispose();
            _root = null;
        }
    }

    private static bool IsInStore(StoreLocation location, string thumbprint)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, location);
            store.Open(OpenFlags.ReadOnly);
            return store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false).Count > 0;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static string ResolveStoreDir(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "NetLens", "ca");
    }

    private X509Certificate2 EnsureRoot()
    {
        lock (_gate)
        {
            if (_root is not null)
            {
                return _root;
            }

            var path = Path.Combine(_storeDir, RootFileName);
            if (File.Exists(path))
            {
                try
                {
                    _root = X509CertificateLoader.LoadPkcs12(
                        File.ReadAllBytes(path),
                        password: null,
                        X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
                    return _root;
                }
                catch (CryptographicException ex)
                {
                    throw new NetLensException(
                        new ErrorInfo(
                            ErrorKind.Storage,
                            "proxy.ca_load_failed",
                            $"加载根证书失败：{path}",
                            "请检查文件权限，或删除损坏的 root.pfx 后重试以重新生成。"),
                        ex);
                }
                catch (IOException ex)
                {
                    throw new NetLensException(
                        new ErrorInfo(ErrorKind.Storage, "proxy.ca_load_failed", $"读取根证书失败：{path}"), ex);
                }
            }

            _root = CreateAndPersistRoot(path);
            return _root;
        }
    }

    private X509Certificate2 CreateAndPersistRoot(string path)
    {
        try
        {
            Directory.CreateDirectory(_storeDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new NetLensException(
                new ErrorInfo(ErrorKind.Storage, "proxy.ca_store_unavailable", $"无法创建证书目录：{_storeDir}"), ex);
        }

        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={_options.CommonName}, O=NetLens",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
            critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        var now = DateTimeOffset.UtcNow;
        using var created = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(_options.RootValidYears));
        var pfx = created.Export(X509ContentType.Pfx);
        var temp = $"{path}.tmp-{Guid.NewGuid():N}";
        try
        {
            File.WriteAllBytes(temp, pfx);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new NetLensException(
                new ErrorInfo(ErrorKind.Storage, "proxy.ca_write_failed", $"写入根证书失败：{path}", "请检查目录写入权限。"),
                ex);
        }

        return X509CertificateLoader.LoadPkcs12(pfx, password: null, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 临时文件清理失败不覆盖主错误。
        }
        catch (UnauthorizedAccessException)
        {
            // 临时文件清理失败不覆盖主错误。
        }
    }
}
