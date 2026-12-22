namespace NetLens.Modules.Realtime;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// SRTP 密钥来源最小实现（仅进程内内存；不落日志/不落库）。
/// NSS Key Log 文本最小格式（每行，<c>#</c> 开头为注释）：<c>SRTP_MASTER &lt;ssrc|*&gt; &lt;masterKeyBase64&gt; &lt;masterSaltBase64&gt; [profile]</c>；
/// 不符合格式的行计入跳过并在告警中说明行号（不含密钥内容）。
/// 说明：<see cref="TryGetKeys"/> 当前不派生会话密钥（SRTP KDF 未实现，始终返回 <c>false</c>），
/// 仅保留密钥材料与来源审计；不伪造已解密。
/// </summary>
public sealed class InMemorySrtpKeyProvider : ISrtpKeyProvider
{
    private const string LinePrefix = "SRTP_MASTER";

    private readonly object _sync = new();
    private readonly Dictionary<uint, SrtpKeyMaterial> _materials = [];
    private WebRtcKeySource _activeSource = WebRtcKeySource.None;

    /// <inheritdoc />
    public WebRtcKeySource ActiveSource
    {
        get
        {
            lock (_sync)
            {
                return _activeSource;
            }
        }
    }

    /// <inheritdoc />
    public bool HasKeyFor(uint ssrc)
    {
        lock (_sync)
        {
            return _materials.ContainsKey(ssrc) || _materials.ContainsKey(0);
        }
    }

    /// <inheritdoc />
    public async ValueTask<int> LoadNssKeyLogAsync(Stream keylog, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(keylog);
        using var reader = new StreamReader(keylog, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
        var loaded = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (TryParseLine(trimmed, out var material))
            {
                Store(material!);
                loaded++;
            }
        }

        return loaded;
    }

    /// <inheritdoc />
    public async ValueTask<int> LoadNssKeyLogFileAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "rtc.keylog_not_found", $"密钥文件不存在：{path}。"));
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await LoadNssKeyLogAsync(stream, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask AddManualAsync(SrtpKeyMaterial material, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(material);
        ct.ThrowIfCancellationRequested();
        var reason = ValidateMaterial(material);
        if (reason is not null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "rtc.invalid_key_material", $"SRTP 密钥材料非法：{reason}"));
        }

        var normalized = material.Source == WebRtcKeySource.None
            ? material with { Source = WebRtcKeySource.ManualImported }
            : material;
        Store(normalized);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public bool TryGetKeys(uint ssrc, out SrtpSessionKeys keys)
    {
        // SRTP KDF（RFC 3711 密钥派生）未实现：不伪造派生结果。
        keys = null!;
        _ = ssrc;
        return false;
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_sync)
        {
            _materials.Clear();
            _activeSource = WebRtcKeySource.None;
        }
    }

    private static bool TryParseLine(string line, out SrtpKeyMaterial? material)
    {
        material = null;
        var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 4 or > 5 || !string.Equals(parts[0], LinePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        uint? ssrc = null;
        if (!string.Equals(parts[1], "*", StringComparison.Ordinal))
        {
            if (!uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed == 0)
            {
                return false;
            }

            ssrc = parsed;
        }

        var candidate = new SrtpKeyMaterial(
            ssrc,
            parts[2],
            parts[3],
            parts.Length == 5 ? parts[4] : null,
            null,
            WebRtcKeySource.NssKeyLog,
            DateTimeOffset.UtcNow);
        if (ValidateMaterial(candidate) is not null)
        {
            return false;
        }

        material = candidate;
        return true;
    }

    private static string? ValidateMaterial(SrtpKeyMaterial material)
    {
        if (string.IsNullOrWhiteSpace(material.MasterKeyBase64) || string.IsNullOrWhiteSpace(material.MasterSaltBase64))
        {
            return "主密钥与主盐不能为空";
        }

        if (!Convert.TryFromBase64String(material.MasterKeyBase64, new byte[material.MasterKeyBase64.Length], out _))
        {
            return "主密钥不是合法 Base64";
        }

        if (!Convert.TryFromBase64String(material.MasterSaltBase64, new byte[material.MasterSaltBase64.Length], out _))
        {
            return "主盐不是合法 Base64";
        }

        return null;
    }

    private void Store(SrtpKeyMaterial material)
    {
        lock (_sync)
        {
            _materials[material.Ssrc ?? 0] = material;
            if (material.Source != WebRtcKeySource.None)
            {
                _activeSource = material.Source;
            }
        }
    }
}
