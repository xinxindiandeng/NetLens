namespace NetLens.Services.Replay;

using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>发送方案（M13/发送器）：可保存的 TCP / UDP 发送配置，载荷以 Hex 文本存储。</summary>
/// <param name="Id">方案标识（空表示新建时分配）。</param>
/// <param name="Name">方案名称。</param>
/// <param name="Transport">传输（Tcp / Udp）。</param>
/// <param name="Host">目标主机（IP 或域名）。</param>
/// <param name="Port">目标端口（1–65535）。</param>
/// <param name="PayloadHex">载荷 Hex（忽略空白与 <c>-</c>）。</param>
/// <param name="RepeatCount">发送次数（1–1000）。</param>
/// <param name="IntervalMs">发送间隔（毫秒，0–600000）。</param>
public sealed record SenderScheme(
    string Id,
    string Name,
    SendTransport Transport,
    string Host,
    int Port,
    string PayloadHex,
    int RepeatCount = 1,
    int IntervalMs = 0);

/// <summary>发送请求（未解析目标地址的原始输入）。</summary>
/// <param name="Transport">传输（Tcp / Udp）。</param>
/// <param name="Host">目标主机（IP 或域名）。</param>
/// <param name="Port">目标端口（1–65535）。</param>
/// <param name="PayloadHex">载荷 Hex（忽略空白与 <c>-</c>）。</param>
/// <param name="RepeatCount">发送次数（1–1000）。</param>
/// <param name="IntervalMs">发送间隔（毫秒，0–600000）。</param>
public sealed record ComposerSendRequest(
    SendTransport Transport,
    string Host,
    int Port,
    string PayloadHex,
    int RepeatCount = 1,
    int IntervalMs = 0);

/// <summary>
/// 发送器服务（UI 规范 §26.5）：校验发送输入、解析目标主机、组装 <see cref="SendPlan"/> 并委托 <see cref="IPacketSender"/>；
/// 同时提供发送方案（<see cref="SenderScheme"/>）的增删改查与可选 JSON 持久化（<c>config/composer-schemes.json</c>）。
/// 只做编排与校验，不做网络发送细节（由 <see cref="IPacketSender"/> 承担）。
/// </summary>
public sealed class ComposerService
{
    /// <summary>发送次数上限。</summary>
    public const int MaxRepeatCount = 1000;

    /// <summary>发送间隔上限（毫秒）。</summary>
    public const int MaxIntervalMs = 600_000;

    private static readonly JsonSerializerOptions FileJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IPacketSender _sender;
    private readonly IClock _clock;
    private readonly string? _schemesPath;
    private readonly object _sync = new();
    private readonly List<SenderScheme> _schemes = [];
    private bool _loaded;

    /// <summary>构造发送器服务。</summary>
    /// <param name="sender">包发送器（TCP / UDP）。</param>
    /// <param name="clock">时钟（可空，默认系统时钟）。</param>
    /// <param name="schemesPath">方案持久化路径（可空 = 仅内存）。</param>
    public ComposerService(IPacketSender sender, IClock? clock = null, string? schemesPath = null)
    {
        ArgumentNullException.ThrowIfNull(sender);
        _sender = sender;
        _clock = clock ?? SystemClock.Instance;
        _schemesPath = string.IsNullOrWhiteSpace(schemesPath) ? null : schemesPath;
    }

    /// <summary>方案持久化路径（未配置为 <c>null</c>）。</summary>
    public string? SchemesPath => _schemesPath;

    /// <summary>校验并发送一次请求；参数非法返回校验失败，目标解析失败返回 <c>composer.resolve_failed</c>。</summary>
    /// <param name="request">发送请求。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<SendResult>> SendAsync(ComposerSendRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Validate(request) is { } error)
        {
            return Result<SendResult>.Failure(error);
        }

        var payload = ParseHex(request.PayloadHex);
        var target = await ResolveEndpointAsync(request.Host.Trim(), request.Port, ct).ConfigureAwait(false);
        if (target.Error is not null)
        {
            return Result<SendResult>.Failure(target.Error);
        }

        var plan = new SendPlan(
            $"composer-{Guid.NewGuid():N}",
            request.Transport,
            new Endpoint(IPAddress.Any, 0),
            target.Endpoint!.Value,
            payload,
            request.RepeatCount,
            TimeSpan.FromMilliseconds(request.IntervalMs),
            Id: Guid.NewGuid());
        try
        {
            return await _sender.SendAsync(plan, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result<SendResult>.Failure(new ErrorInfo(ErrorKind.Internal, "composer.send_failed", $"发送失败：{ex.Message}"));
        }
    }

    /// <summary>列出全部发送方案（按保存顺序；首次访问从文件加载）。</summary>
    public IReadOnlyList<SenderScheme> ListSchemes()
    {
        lock (_sync)
        {
            EnsureLoaded();
            return [.. _schemes];
        }
    }

    /// <summary>保存发送方案（空 Id 分配新 Id，同 Id 覆盖）；字段非法抛 <see cref="NetLensException"/>（Validation）。</summary>
    /// <param name="scheme">方案。</param>
    public SenderScheme SaveScheme(SenderScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var name = (scheme.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw Invalid("composer.invalid_name", "方案名称不能为空。");
        }

        if (Validate(new ComposerSendRequest(scheme.Transport, scheme.Host, scheme.Port, scheme.PayloadHex, scheme.RepeatCount, scheme.IntervalMs)) is { } error)
        {
            throw new NetLensException(error);
        }

        var normalized = scheme with
        {
            Id = string.IsNullOrWhiteSpace(scheme.Id) ? Guid.NewGuid().ToString("N") : scheme.Id.Trim(),
            Name = name,
            Host = scheme.Host.Trim(),
            PayloadHex = CompactHex(scheme.PayloadHex),
        };
        lock (_sync)
        {
            EnsureLoaded();
            var index = _schemes.FindIndex(item => string.Equals(item.Id, normalized.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _schemes[index] = normalized;
            }
            else
            {
                _schemes.Add(normalized);
            }

            Persist();
        }

        return normalized;
    }

    /// <summary>删除发送方案；不存在返回 <c>false</c>。</summary>
    /// <param name="id">方案标识。</param>
    public bool DeleteScheme(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        lock (_sync)
        {
            EnsureLoaded();
            var removed = _schemes.RemoveAll(item => string.Equals(item.Id, id.Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                Persist();
            }

            return removed;
        }
    }

    /// <summary>导出全部发送方案的 JSON（与 <c>config/composer-schemes.json</c> 同格式，可直接回灌导入）。</summary>
    public string ExportSchemesJson()
    {
        lock (_sync)
        {
            EnsureLoaded();
            return JsonSerializer.Serialize(_schemes, FileJsonOptions);
        }
    }

    /// <summary>
    /// 从 JSON 导入发送方案（与方案文件同格式）：先整批校验，全部合法才逐条保存，避免导入一半留下残缺列表；
    /// 同 Id 覆盖、无 Id 分配新 Id。返回导入条数。
    /// </summary>
    /// <param name="json">方案 JSON 文本。</param>
    public int ImportSchemes(string json)
    {
        List<SenderScheme>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<SenderScheme>>(json ?? string.Empty, FileJsonOptions);
        }
        catch (JsonException ex)
        {
            throw Invalid("composer.invalid_scheme_file", $"方案文件不是合法 JSON：{ex.Message}");
        }

        if (parsed is null || parsed.Count == 0)
        {
            throw Invalid("composer.empty_scheme_file", "方案文件里没有可导入的方案。");
        }

        foreach (var scheme in parsed)
        {
            if (scheme is null)
            {
                throw Invalid("composer.invalid_scheme_file", "方案文件含空条目。");
            }

            if (string.IsNullOrWhiteSpace(scheme.Name))
            {
                throw Invalid("composer.invalid_name", "方案名称不能为空。");
            }

            if (Validate(new ComposerSendRequest(scheme.Transport, scheme.Host, scheme.Port, scheme.PayloadHex, scheme.RepeatCount, scheme.IntervalMs)) is { } error)
            {
                throw new NetLensException(error);
            }
        }

        foreach (var scheme in parsed)
        {
            SaveScheme(scheme);
        }

        return parsed.Count;
    }

    /// <summary>校验发送请求；合法返回 <c>null</c>，非法返回 <see cref="ErrorInfo"/>。</summary>
    /// <param name="request">发送请求。</param>
    public static ErrorInfo? Validate(ComposerSendRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Transport == SendTransport.Raw)
        {
            return new ErrorInfo(ErrorKind.Unsupported, "composer.unsupported_transport", "原始帧注入（Raw）尚未支持，请改用 TCP 或 UDP。");
        }

        if (request.Transport is not (SendTransport.Tcp or SendTransport.Udp))
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_transport", $"不支持的传输类型：{request.Transport}。");
        }

        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_host", "目标主机不能为空。");
        }

        if (request.Port is < 1 or > 65535)
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_port", $"目标端口非法：{request.Port}（应在 1–65535）。");
        }

        var payload = CompactHex(request.PayloadHex);
        if (payload.Length == 0)
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_payload", "载荷 Hex 不能为空。");
        }

        if (payload.Length % 2 != 0 || !IsHex(payload))
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_payload", "载荷必须是偶数长度的十六进制字符串（如 48 65 6c 6c 6f）。");
        }

        if (request.RepeatCount is < 1 or > MaxRepeatCount)
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_repeat", $"发送次数非法：{request.RepeatCount}（应在 1–{MaxRepeatCount}）。");
        }

        if (request.IntervalMs is < 0 or > MaxIntervalMs)
        {
            return new ErrorInfo(ErrorKind.Validation, "composer.invalid_interval", $"发送间隔非法：{request.IntervalMs} 毫秒（应在 0–{MaxIntervalMs}）。");
        }

        return null;
    }

    private static NetLensException Invalid(string code, string message) => new(new ErrorInfo(ErrorKind.Validation, code, message));

    private static string CompactHex(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    private static bool IsHex(string text)
    {
        foreach (var ch in text)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] ParseHex(string? text)
    {
        var compact = CompactHex(text);
        return Convert.FromHexString(compact);
    }

    private static async Task<(Endpoint? Endpoint, ErrorInfo? Error)> ResolveEndpointAsync(string host, int port, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            return (new Endpoint(literal, port), null);
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var address = addresses.FirstOrDefault(item => item.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault();
            return address is null
                ? (null, new ErrorInfo(ErrorKind.Network, "composer.resolve_failed", $"解析失败：{host} 没有可用地址。"))
                : (new Endpoint(address, port), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (SocketException ex)
        {
            return (null, new ErrorInfo(ErrorKind.Network, "composer.resolve_failed", $"解析失败：{host}（{ex.Message}）"));
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        if (_schemesPath is null || !File.Exists(_schemesPath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_schemesPath, System.Text.Encoding.UTF8);
            var stored = JsonSerializer.Deserialize<List<SenderScheme>>(json, FileJsonOptions);
            if (stored is not null)
            {
                foreach (var item in stored)
                {
                    if (item is not null && !string.IsNullOrWhiteSpace(item.Id))
                    {
                        _schemes.Add(item);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // 文件损坏或不可读时回退空列表，不覆盖原文件。
        }
    }

    private void Persist()
    {
        if (_schemesPath is null)
        {
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(_schemesPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(_schemes, FileJsonOptions);
        var temp = _schemesPath + ".tmp";
        File.WriteAllText(temp, json, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, _schemesPath, overwrite: true);
    }
}
