namespace NetLens.UI;

using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Replay;
using NetLens.UI.Services;

/// <summary>发送器面板的一个输入字段。</summary>
/// <param name="Label">字段名。</param>
/// <param name="Watermark">占位提示（含示例）。</param>
/// <param name="Multiline">是否多行输入。</param>
internal sealed record ComposerField(string Label, string Watermark, bool Multiline = false);

/// <summary>
/// 发送器面板定义（UI 规范 §26.4.5 发送器 / §26.4.6 HTTP 发送器）：TCP/UDP 走 <see cref="IPacketSender"/>，
/// HTTP 走 <see cref="ReplayService"/> 以明文 http 新建连接发送；均不回抓响应、不修改规则。
/// </summary>
/// <param name="Id">面板 Id。</param>
/// <param name="Title">面板标题。</param>
/// <param name="Http">是否 HTTP 发送器。</param>
/// <param name="Fields">输入字段（顺序固定）。</param>
/// <param name="Hint">顶部说明（如实标注未实现部分）。</param>
internal sealed record ComposerSpec(string Id, string Title, bool Http, IReadOnlyList<ComposerField> Fields, string Hint)
{
    /// <summary>发送器（TCP/UDP）。</summary>
    public static readonly ComposerSpec Send = new(
        "composer",
        "发送器",
        Http: false,
        [
            new ComposerField("传输", "TCP 或 UDP"),
            new ComposerField("目标", "127.0.0.1:9000"),
            new ComposerField("载荷", "Hex，如 48 65 6c 6c 6f", Multiline: true),
            new ComposerField("次数", "1–1000，缺省 1"),
            new ComposerField("间隔毫秒", "0–600000，缺省 0"),
        ],
        "按 IPacketSender 真实发送 TCP / UDP（原始帧 Raw 未实现）；发送后不等待回包、不改规则。");

    /// <summary>HTTP 发送器。</summary>
    public static readonly ComposerSpec HttpSend = new(
        "http-composer",
        "HTTP 发送器",
        Http: true,
        [
            new ComposerField("方法", "GET"),
            new ComposerField("URL", "http://example.com/path"),
            new ComposerField("头", "每行一条 Name: Value", Multiline: true),
            new ComposerField("体", "请求体（UTF-8）", Multiline: true),
            new ComposerField("次数", "1–1000，缺省 1"),
            new ComposerField("间隔毫秒", "0–600000，缺省 0"),
        ],
        "按 ReplayService 以明文 http 新建连接发送（无 TLS 客户端、https 请走代理抓包）；可循环多次，收到回包后可「查看响应」。");

    /// <summary>按面板 Id 取定义；未登记的面板返回 <c>null</c>（仍走纯不可用页）。</summary>
    /// <param name="panelId">面板 Id。</param>
    public static ComposerSpec? For(string panelId) => panelId switch
    {
        "composer" => Send,
        "http-composer" => HttpSend,
        _ => null,
    };
}

/// <summary>发送计划草稿（目标主机未解析，DNS 由面板在发送时完成）。</summary>
/// <param name="Transport">传输方式。</param>
/// <param name="Host">目标主机（IP 或域名）。</param>
/// <param name="Port">目标端口。</param>
/// <param name="Payload">载荷字节。</param>
/// <param name="RepeatCount">发送次数。</param>
/// <param name="Interval">发送间隔。</param>
internal sealed record ComposerDraft(
    SendTransport Transport,
    string Host,
    int Port,
    byte[] Payload,
    int RepeatCount,
    TimeSpan Interval);

/// <summary>发送器表单校验与构造（纯函数，供面板与测试共用）。</summary>
internal static class ComposerInput
{
    /// <summary>由表单构造 HTTP 请求（仅明文 http）。</summary>
    /// <param name="method">方法（空 = GET）。</param>
    /// <param name="url">完整 URL。</param>
    /// <param name="headersText">头文本（每行 <c>Name: Value</c>）。</param>
    /// <param name="bodyText">请求体（UTF-8，空 = 无体）。</param>
    /// <param name="request">构造结果。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TryBuildHttp(
        string? method,
        string? url,
        string? headersText,
        string? bodyText,
        out HttpRequestData? request,
        out string? error)
    {
        request = null;
        error = null;
        var trimmedMethod = string.IsNullOrWhiteSpace(method) ? "GET" : method.Trim().ToUpperInvariant();
        if (trimmedMethod.Contains(' '))
        {
            error = "方法非法：不能包含空格。";
            return false;
        }

        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var uri))
        {
            error = "URL 非法：需要完整地址，如 http://example.com/path。";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            error = $"仅支持明文 http（当前 {uri.Scheme}）：未实现 TLS 客户端。";
            return false;
        }

        var headers = new HttpHeaders();
        foreach (var line in (headersText ?? string.Empty).Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var colon = trimmed.IndexOf(':');
            if (colon <= 0)
            {
                error = $"头非法：{trimmed}（需要 Name: Value）。";
                return false;
            }

            headers.Add(trimmed[..colon].Trim(), trimmed[(colon + 1)..].Trim());
        }

        var body = string.IsNullOrEmpty(bodyText)
            ? BodyPayload.Empty
            : new BodyPayload(Encoding.UTF8.GetBytes(bodyText), headers.Get("Content-Type"));
        request = new HttpRequestData(
            trimmedMethod,
            Uri.UriSchemeHttp,
            uri.Authority,
            uri.AbsolutePath.Length == 0 ? "/" : uri.AbsolutePath,
            uri.Query,
            "HTTP/1.1",
            headers,
            body,
            DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>由表单构造 TCP/UDP 发送草稿。</summary>
    /// <param name="transportText">传输文本（TCP / UDP，空 = TCP）。</param>
    /// <param name="targetText">目标（host:port）。</param>
    /// <param name="payloadText">载荷 Hex（空白与 <c>-</c> 忽略）。</param>
    /// <param name="repeatText">次数（空 = 1）。</param>
    /// <param name="intervalText">间隔毫秒（空 = 0）。</param>
    /// <param name="draft">构造结果。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TryBuildDraft(
        string? transportText,
        string? targetText,
        string? payloadText,
        string? repeatText,
        string? intervalText,
        out ComposerDraft? draft,
        out string? error)
    {
        draft = null;
        error = null;
        var transportLabel = (transportText ?? string.Empty).Trim();
        SendTransport transport;
        if (transportLabel.Length == 0 || transportLabel.Equals("TCP", StringComparison.OrdinalIgnoreCase))
        {
            transport = SendTransport.Tcp;
        }
        else if (transportLabel.Equals("UDP", StringComparison.OrdinalIgnoreCase))
        {
            transport = SendTransport.Udp;
        }
        else
        {
            error = $"传输非法：{transportLabel}（只支持 TCP / UDP）。";
            return false;
        }

        if (!TryParseTarget(targetText, out var host, out var port, out error))
        {
            return false;
        }

        if (!TryParseHex(payloadText, out var payload, out error))
        {
            return false;
        }

        var repeat = 1;
        TimeSpan interval;
        if (!TryParseRepeatAndInterval(repeatText, intervalText, out repeat, out interval, out error))
        {
            return false;
        }

        draft = new ComposerDraft(transport, host, port, payload, repeat, interval);
        return true;
    }

    /// <summary>解析次数与间隔（空 = 缺省 1 次 / 0 毫秒）。</summary>
    /// <param name="repeatText">次数文本。</param>
    /// <param name="intervalText">间隔毫秒文本。</param>
    /// <param name="repeat">发送次数。</param>
    /// <param name="interval">发送间隔。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TryParseRepeatAndInterval(
        string? repeatText,
        string? intervalText,
        out int repeat,
        out TimeSpan interval,
        out string? error)
    {
        repeat = 1;
        interval = TimeSpan.Zero;
        error = null;
        if (!string.IsNullOrWhiteSpace(repeatText) && !int.TryParse(repeatText.Trim(), out repeat))
        {
            error = $"次数非法：{repeatText}（需要整数）。";
            return false;
        }

        if (repeat is < 1 or > 1000)
        {
            error = $"次数非法：{repeat}（应在 1–1000）。";
            return false;
        }

        var intervalMs = 0;
        if (!string.IsNullOrWhiteSpace(intervalText) && !int.TryParse(intervalText.Trim(), out intervalMs))
        {
            error = $"间隔非法：{intervalText}（需要整数毫秒）。";
            return false;
        }

        if (intervalMs is < 0 or > 600_000)
        {
            error = $"间隔非法：{intervalMs}（应在 0–600000 毫秒）。";
            return false;
        }

        interval = TimeSpan.FromMilliseconds(intervalMs);
        return true;
    }

    /// <summary>由表单构造发送方案（空名称 / 表单非法返回中文原因）。</summary>
    /// <param name="name">方案名称。</param>
    /// <param name="existingId">已有方案 Id（为空表示新建）。</param>
    /// <param name="transportText">传输文本（TCP / UDP，空 = TCP）。</param>
    /// <param name="targetText">目标（host:port）。</param>
    /// <param name="payloadText">载荷 Hex。</param>
    /// <param name="repeatText">次数（空 = 1）。</param>
    /// <param name="intervalText">间隔毫秒（空 = 0）。</param>
    /// <param name="scheme">构造结果。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TrySchemeFromInput(
        string? name,
        string? existingId,
        string? transportText,
        string? targetText,
        string? payloadText,
        string? repeatText,
        string? intervalText,
        out SenderSchemeDto? scheme,
        out string? error)
    {
        scheme = null;
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            error = "方案名称不能为空。";
            return false;
        }

        if (!TryBuildDraft(transportText, targetText, payloadText, repeatText, intervalText, out var draft, out error))
        {
            return false;
        }

        scheme = new SenderSchemeDto(
            existingId ?? string.Empty,
            trimmed,
            draft!.Transport.ToString().ToLowerInvariant(),
            draft.Host,
            draft.Port,
            Convert.ToHexString(draft.Payload),
            draft.RepeatCount,
            (int)draft.Interval.TotalMilliseconds);
        return true;
    }

    /// <summary>把发送方案回填到 TCP / UDP 表单（传输 / 目标 / 载荷 Hex / 次数 / 间隔）。</summary>
    /// <param name="scheme">发送方案。</param>
    public static (string Transport, string Target, string PayloadHex, string Repeat, string Interval) FillFields(SenderSchemeDto scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        var target = scheme.Host.Contains(':', StringComparison.Ordinal) && !scheme.Host.StartsWith('[')
            ? $"[{scheme.Host}]:{scheme.Port}"
            : $"{scheme.Host}:{scheme.Port}";
        return (
            scheme.Transport.ToUpperInvariant(),
            target,
            scheme.PayloadHex,
            scheme.RepeatCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            scheme.IntervalMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>解析 <c>host:port</c>（IPv6 写 <c>[::1]:80</c>）。</summary>
    /// <param name="text">目标文本。</param>
    /// <param name="host">主机。</param>
    /// <param name="port">端口。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TryParseTarget(string? text, out string host, out int port, out string? error)
    {
        host = string.Empty;
        port = 0;
        error = null;
        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            error = "目标不能为空：填写 host:port，如 127.0.0.1:9000。";
            return false;
        }

        string portText;
        if (trimmed.StartsWith('['))
        {
            var closing = trimmed.IndexOf(']');
            if (closing <= 1 || closing == trimmed.Length - 1 || trimmed[closing + 1] != ':')
            {
                error = $"目标非法：{trimmed}（IPv6 请写 [::1]:80）。";
                return false;
            }

            host = trimmed[1..closing];
            portText = trimmed[(closing + 2)..];
        }
        else
        {
            var colon = trimmed.LastIndexOf(':');
            if (colon <= 0 || colon == trimmed.Length - 1)
            {
                error = $"目标非法：{trimmed}（需要 host:port）。";
                return false;
            }

            host = trimmed[..colon];
            portText = trimmed[(colon + 1)..];
        }

        if (!int.TryParse(portText.Trim(), out port) || port is < 1 or > 65535)
        {
            error = $"端口非法：{portText}（应在 1–65535）。";
            return false;
        }

        return true;
    }

    /// <summary>解析 Hex 载荷（忽略空白与 <c>-</c>）。</summary>
    /// <param name="text">Hex 文本。</param>
    /// <param name="bytes">解析结果。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TryParseHex(string? text, out byte[] bytes, out string? error)
    {
        bytes = [];
        error = null;
        var compact = new StringBuilder();
        foreach (var ch in text ?? string.Empty)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            compact.Append(ch);
        }

        if (compact.Length == 0)
        {
            error = "载荷不能为空：填写 Hex，如 48 65 6c 6c 6f。";
            return false;
        }

        try
        {
            bytes = Convert.FromHexString(compact.ToString());
            return true;
        }
        catch (FormatException)
        {
            error = "载荷不是合法 Hex：只能包含 0-9 / a-f，且长度为偶数。";
            return false;
        }
    }
}

/// <summary>
/// 发送器面板（§26.4.5 / §26.4.6）：表单校验后真实发送一次（可循环），结果只显示发送回执；
/// 未接入的服务在状态行如实说明，不伪造成功。
/// </summary>
internal sealed class ComposerPanel
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(30);
    private static readonly Endpoint DefaultSource = new(IPAddress.Any, 0);

    private readonly ComposerSpec _spec;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly ComposerService? _composer;
    private readonly ReplayService? _replay;
    private readonly ManageSenderSchemesUseCase? _schemes;
    private readonly TextBox? _schemeName;
    private readonly StackPanel? _schemeList;
    private readonly TextBlock? _schemeStatus;
    private readonly TextBlock _status;
    private readonly Border? _responseButton;
    private readonly List<TextBox> _inputs = [];
    private CancellationTokenSource? _sendCts;
    private bool _stopRequested;
    private ReplayHttpResponse? _lastResponse;
    private string? _lastResponseTarget;

    /// <summary>构建发送器面板。</summary>
    /// <param name="host">主窗口（状态提示、弹窗宿主）。</param>
    /// <param name="ui">UI 服务（文件选择：方案导入 / 导出）。</param>
    /// <param name="spec">面板定义。</param>
    /// <param name="composer">发送器服务（TCP/UDP；未装配为 <c>null</c>）。</param>
    /// <param name="replay">重放服务（HTTP；未装配为 <c>null</c>）。</param>
    /// <param name="schemes">发送方案管理用例（可选；提供时 TCP/UDP 面板可保存 / 填入 / 删除 / 导入 / 导出方案）。</param>
    public ComposerPanel(
        MainWindow host,
        UiServices ui,
        ComposerSpec spec,
        ComposerService? composer,
        ReplayService? replay,
        ManageSenderSchemesUseCase? schemes = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(spec);
        _host = host;
        _ui = ui;
        _spec = spec;
        _composer = composer;
        _replay = replay;
        _schemes = schemes;
        var palette = Ui.P;

        var hint = Ui.Text(spec.Hint, 10.5, palette.Muted);
        hint.TextWrapping = TextWrapping.Wrap;
        var banner = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Child = hint,
        };

        var form = new StackPanel { Spacing = 8 };
        foreach (var field in spec.Fields)
        {
            var box = Ui.Input(
                watermark: field.Watermark,
                mono: true,
                height: field.Multiline ? 88 : 26,
                multiline: field.Multiline);
            _inputs.Add(box);
            form.Children.Add(new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    Ui.Text(field.Label, 10.5, palette.Muted),
                    box,
                },
            });
        }

        var actions = Ui.HStack(6);
        _status = Ui.Text(ReadyText(), 10.5, palette.Muted, ellipsis: true, mono: true);
        _status.TextWrapping = TextWrapping.Wrap;
        actions.Children.Add(Button("发送", SendAsync, accent: true));
        actions.Children.Add(Button("停止", () =>
        {
            StopSend();
            return Task.CompletedTask;
        }));
        if (spec.Http)
        {
            _responseButton = Button("查看响应", () =>
            {
                ShowResponse();
                return Task.CompletedTask;
            });
            actions.Children.Add(_responseButton);
        }

        actions.Children.Add(Button("清空", () =>
        {
            foreach (var box in _inputs)
            {
                box.Text = string.Empty;
            }

            _status.Text = "已清空表单。";
            return Task.CompletedTask;
        }));

        var body = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(12, 10, 12, 10),
            Children =
            {
                Ui.Text(spec.Title, 13, palette.Text, FontWeight.SemiBold),
                banner,
                form,
                actions,
                _status,
            },
        };

        if (!spec.Http)
        {
            _schemeStatus = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
            _schemeStatus.TextWrapping = TextWrapping.Wrap;
            var schemeHeader = Ui.Text("发送方案（TCP / UDP）", 12, palette.Text, FontWeight.SemiBold);
            body.Children.Add(schemeHeader);
            if (schemes is null)
            {
                _schemeStatus.Text = "发送方案管理未接入：当前宿主没有 ManageSenderSchemesUseCase。";
                body.Children.Add(_schemeStatus);
            }
            else
            {
                _schemeName = Ui.Input(watermark: "方案名称（保存当前表单）");
                _schemeName.Width = 240;
                _schemeList = new StackPanel { Spacing = 4 };
                var schemeActions = Ui.HStack(6);
                schemeActions.Children.Add(_schemeName);
                schemeActions.Children.Add(Button("保存当前为方案", SaveSchemeAsync, accent: true));
                schemeActions.Children.Add(Button("刷新方案", ReloadSchemesAsync));
                schemeActions.Children.Add(Button("导入…", ImportSchemesAsync));
                schemeActions.Children.Add(Button("导出…", ExportSchemesAsync));
                body.Children.Add(schemeActions);
                body.Children.Add(_schemeList);
                body.Children.Add(_schemeStatus);
                _ = ReloadSchemesAsync();
            }
        }

        Root = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    private string ReadyText() => _spec.Http
        ? "填好请求后点「发送」（明文 http，按 Host 解析目标）。"
        : "填好目标与 Hex 载荷后点「发送」（TCP / UDP，按 次数 × 间隔 循环）。";

    private Border Button(string label, Func<Task> action, bool accent = false)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(label, 10.5, accent ? palette.AccentFg : palette.Muted, accent ? FontWeight.SemiBold : FontWeight.Normal),
            () => _ = RunAsync(action),
            bg: accent ? palette.Accent : null,
            hover: accent ? palette.Accent : null,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Status($"失败：{ex.Message}", failed: true);
        }
    }

    private void Status(string text, bool failed = false) =>
        _status.Text = (failed ? "⚠ " : string.Empty) + text;

    private Task SendAsync() => _spec.Http ? SendHttpAsync() : SendPacketAsync();

    /// <summary>停止当前发送（TCP/UDP 或 HTTP 循环）：取消在途请求，状态行如实标注。</summary>
    private void StopSend()
    {
        if (_sendCts is null)
        {
            Status("当前没有正在进行的发送。");
            return;
        }

        _stopRequested = true;
        _sendCts.Cancel();
        Status("已请求停止：正在中断当前发送…");
    }

    private async Task SendPacketAsync()
    {
        if (_composer is not { } composer)
        {
            Status("发送器未接入：当前宿主没有 ComposerService。", failed: true);
            return;
        }

        if (!ComposerInput.TryBuildDraft(
                Value(0),
                Value(1),
                Value(2),
                Value(3),
                Value(4),
                out var draft,
                out var error))
        {
            Status(error!, failed: true);
            return;
        }

        Status($"正在解析 {draft!.Host} …");
        _stopRequested = false;
        using var cts = new CancellationTokenSource(SendTimeout);
        _sendCts = cts;
        try
        {
            var result = await composer.SendAsync(
                new ComposerSendRequest(
                    draft.Transport,
                    draft.Host,
                    draft.Port,
                    Convert.ToHexString(draft.Payload),
                    draft.RepeatCount,
                    (int)draft.Interval.TotalMilliseconds),
                cts.Token).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                Status($"发送失败：{result.Error!.Message}", failed: true);
                return;
            }

            var receipt = result.Value!;
            var text = $"已发送 {receipt.SentCount} 次 / {receipt.BytesSent} 字节 / {receipt.Elapsed.TotalMilliseconds:F0} ms → {draft.Host}:{draft.Port}";
            if (receipt.FailedCount > 0)
            {
                Status($"{text}；失败 {receipt.FailedCount} 次：{receipt.Error?.Message}", failed: true);
                return;
            }

            Status(text);
        }
        catch (OperationCanceledException)
        {
            Status(_stopRequested ? "已停止发送。" : "已中止：单次发送超过 30 秒未完成。", failed: true);
        }
        finally
        {
            _sendCts = null;
        }
    }

    private async Task SendHttpAsync()
    {
        if (_replay is not { } replay)
        {
            Status("重放服务未接入：当前宿主没有 ReplayService。", failed: true);
            return;
        }

        if (!ComposerInput.TryBuildHttp(Value(0), Value(1), Value(2), Value(3), out var request, out var error))
        {
            Status(error!, failed: true);
            return;
        }

        if (!ComposerInput.TryParseRepeatAndInterval(Value(4), Value(5), out var repeat, out var interval, out error))
        {
            Status(error!, failed: true);
            return;
        }

        _stopRequested = false;
        using var stopCts = new CancellationTokenSource();
        _sendCts = stopCts;
        var startedAt = DateTimeOffset.UtcNow;
        var sent = 0;
        long bytes = 0;
        string? target = null;
        ReplayHttpResponse? lastResponse = null;
        string? failure = null;
        try
        {
            for (var index = 0; index < repeat; index++)
            {
                if (index > 0 && interval > TimeSpan.Zero)
                {
                    await Task.Delay(interval, stopCts.Token).ConfigureAwait(true);
                }

                Status($"正在发送 {index + 1}/{repeat} …");
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(stopCts.Token);
                attemptCts.CancelAfter(SendTimeout);
                var result = await replay.ResendRequestAsync(new ReplayResendRequest(request!), attemptCts.Token).ConfigureAwait(true);
                if (!result.IsSuccess || result.Send is not { } receipt)
                {
                    failure = result.Error?.Message ?? result.Summary?.Warning ?? "未知原因";
                    break;
                }

                sent++;
                bytes += receipt.BytesSent;
                if (result.Target is { } endpoint)
                {
                    target = endpoint.ToString();
                }

                lastResponse = result.Response ?? lastResponse;
            }
        }
        catch (OperationCanceledException)
        {
            failure = _stopRequested ? "已停止发送。" : "单次发送超过 30 秒未完成。";
        }
        finally
        {
            _sendCts = null;
        }

        _lastResponse = lastResponse;
        _lastResponseTarget = target;
        if (_responseButton is not null)
        {
            _responseButton.Opacity = lastResponse is null ? 0.55 : 1;
        }

        var elapsed = (DateTimeOffset.UtcNow - startedAt).TotalMilliseconds;
        var text = $"已发送 {sent}/{repeat} 次 / {bytes} 字节 / {elapsed:F0} ms → {target ?? "（未确定目标）"}";
        if (lastResponse is { } response)
        {
            var preview = string.IsNullOrEmpty(response.BodyPreview) ? "无正文" : OneLine(response.BodyPreview);
            text += $"；最后响应 {response.StatusCode} {response.ReasonPhrase}（{response.BodyBytes} 字节{(response.Truncated ? "，已截断" : string.Empty)}）：{preview}";
        }
        else if (sent > 0)
        {
            text += "（对端未回包或响应无法解析）";
        }

        if (failure is not null)
        {
            Status($"{text}；中止原因：{failure}", failed: true);
            return;
        }

        Status(text);
    }

    /// <summary>查看最近一次 HTTP 响应：状态行 + 响应头 + 正文预览（只读窗口，可复制）。</summary>
    private void ShowResponse()
    {
        if (_lastResponse is not { } response)
        {
            Status("还没有可查看的响应：先点「发送」并成功收到回包。", failed: true);
            return;
        }

        var body = new TextBox
        {
            Text = BuildResponseText(response, _lastResponseTarget),
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = Ui.MonoFont,
            FontSize = 11.5,
            TextWrapping = TextWrapping.NoWrap,
        };
        var window = new Window
        {
            Title = "发送器 · 响应查看",
            Width = 760,
            Height = 540,
            Background = Ui.P.Surface,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Border { Padding = new Thickness(12), Child = body },
        };
        _ = window.ShowDialog(_host);
    }

    /// <summary>拼装响应查看文本（状态行 / 响应头 / 正文预览）。</summary>
    private static string BuildResponseText(ReplayHttpResponse response, string? target)
    {
        var text = new StringBuilder();
        text.Append("目标：").AppendLine(target ?? "-");
        text.Append("状态：").Append(response.StatusCode).Append(' ').AppendLine(response.ReasonPhrase ?? string.Empty);
        text.Append("正文：").Append(response.BodyBytes).Append(" 字节").AppendLine(response.Truncated ? "（已按上限截断）" : string.Empty);
        text.AppendLine();
        text.AppendLine("响应头：");
        foreach (var header in response.Headers)
        {
            text.Append("  ").Append(header.Key).Append(": ").AppendLine(header.Value);
        }

        text.AppendLine();
        text.AppendLine("正文预览：");
        text.Append(response.BodyPreview ?? "（无正文）");
        return text.ToString();
    }

    /// <summary>状态行只显示一行：换行与连续空白压成单个空格，过长截断。</summary>
    private static string OneLine(string text)
    {
        var flat = string.Join(' ', text.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return flat.Length <= 200 ? flat : flat[..200] + "…";
    }

    /// <summary>读取并重建发送方案列表（未接入方案用例时仅提示，不抛异常）。</summary>
    internal async Task ReloadSchemesAsync()
    {
        if (_schemes is null || _schemeList is null || _schemeStatus is null)
        {
            return;
        }

        try
        {
            var result = await _schemes.ListAsync(CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _schemeStatus.Text = "读取发送方案失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            _schemeList.Children.Clear();
            var list = result.Value ?? [];
            if (list.Count == 0)
            {
                _schemeStatus.Text = "暂无发送方案：填好表单并输入方案名称后点「保存当前为方案」。";
                return;
            }

            foreach (var scheme in list)
            {
                _schemeList.Children.Add(BuildSchemeRow(scheme));
            }

            _schemeStatus.Text = $"共 {list.Count} 个发送方案（保存后写入 config/composer-schemes.json）。";
        }
        catch (Exception ex)
        {
            _schemeStatus.Text = "读取发送方案失败：" + ex.Message;
        }
    }

    private Border BuildSchemeRow(SenderSchemeDto scheme)
    {
        var palette = Ui.P;
        var label = Ui.Text(
            $"{scheme.Name} · {scheme.Transport.ToUpperInvariant()} {scheme.Host}:{scheme.Port} · {scheme.RepeatCount} 次 / {scheme.IntervalMs} ms",
            10.5,
            palette.Text,
            ellipsis: true);
        label.Width = 360;
        var row = Ui.HStack(6);
        row.Children.Add(label);
        row.Children.Add(Button("填入", () =>
        {
            ApplyScheme(scheme);
            return Task.CompletedTask;
        }));
        row.Children.Add(Button("删除", () => DeleteSchemeAsync(scheme)));
        return new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4),
            Child = row,
        };
    }

    private void ApplyScheme(SenderSchemeDto scheme)
    {
        var fields = ComposerInput.FillFields(scheme);
        var values = new[] { fields.Transport, fields.Target, fields.PayloadHex, fields.Repeat, fields.Interval };
        for (var i = 0; i < _inputs.Count && i < values.Length; i++)
        {
            _inputs[i].Text = values[i];
        }

        if (_schemeStatus is not null)
        {
            _schemeStatus.Text = $"已填入方案：{scheme.Name}（点「发送」才会真正发包）。";
        }
    }

    private async Task SaveSchemeAsync()
    {
        if (_schemes is null || _schemeStatus is null)
        {
            return;
        }

        if (!ComposerInput.TrySchemeFromInput(
                _schemeName?.Text,
                existingId: null,
                Value(0),
                Value(1),
                Value(2),
                Value(3),
                Value(4),
                out var scheme,
                out var error))
        {
            _schemeStatus.Text = "⚠ " + error;
            return;
        }

        try
        {
            var result = await _schemes.SaveAsync(new SaveSenderSchemeCommand(scheme!), CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _schemeStatus.Text = "⚠ 保存发送方案失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            if (_schemeName is not null)
            {
                _schemeName.Text = string.Empty;
            }

            await ReloadSchemesAsync().ConfigureAwait(true);
            if (_schemeStatus is not null)
            {
                _schemeStatus.Text = $"已保存方案：{result.Value?.Name ?? scheme!.Name}。";
            }
        }
        catch (Exception ex)
        {
            _schemeStatus.Text = "⚠ 保存发送方案失败：" + ex.Message;
        }
    }

    /// <summary>导入发送方案文件（与 config/composer-schemes.json 同格式；整批校验失败不写入任何方案）。</summary>
    private async Task ImportSchemesAsync()
    {
        if (_schemes is null || _schemeStatus is null)
        {
            return;
        }

        var picked = await _ui.Files.PickOpenAsync(new UiFilePickerOptions("导入发送方案（.json）", ["*.json"])).ConfigureAwait(true);
        if (picked.Count == 0)
        {
            return;
        }

        string text;
        try
        {
            text = await File.ReadAllTextAsync(picked[0]).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _schemeStatus.Text = "⚠ 读取方案文件失败：" + ex.Message;
            return;
        }

        var result = await _schemes.ImportJsonAsync(new ImportSenderSchemesCommand(text), CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _schemeStatus.Text = "⚠ 导入发送方案失败：" + (result.Error?.Message ?? "未知原因");
            return;
        }

        await ReloadSchemesAsync().ConfigureAwait(true);
        if (_schemeStatus is not null)
        {
            _schemeStatus.Text = $"已导入 {result.Value} 个发送方案 · {Path.GetFileName(picked[0])}。";
        }
    }

    /// <summary>导出全部发送方案到 JSON 文件（与方案文件同格式，可直接回灌「导入…」）。</summary>
    private async Task ExportSchemesAsync()
    {
        if (_schemes is null || _schemeStatus is null)
        {
            return;
        }

        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions("导出发送方案（.json）", ["*.json"])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var result = await _schemes.ExportJsonAsync(CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            _schemeStatus.Text = "⚠ 导出发送方案失败：" + (result.Error?.Message ?? "未知原因");
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, result.Value ?? "[]").ConfigureAwait(true);
            _schemeStatus.Text = $"已导出方案文件 · {Path.GetFileName(path)}。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _schemeStatus.Text = "⚠ 写入方案文件失败：" + ex.Message;
        }
    }

    private async Task DeleteSchemeAsync(SenderSchemeDto scheme)
    {
        if (_schemes is null || _schemeStatus is null)
        {
            return;
        }

        try
        {
            var result = await _schemes.DeleteAsync(new DeleteSenderSchemeCommand(scheme.Id), CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                _schemeStatus.Text = "⚠ 删除发送方案失败：" + (result.Error?.Message ?? "未知原因");
                return;
            }

            await ReloadSchemesAsync().ConfigureAwait(true);
            if (_schemeStatus is not null)
            {
                _schemeStatus.Text = result.Value
                    ? $"已删除方案：{scheme.Name}。"
                    : $"方案不存在或已删除：{scheme.Name}。";
            }
        }
        catch (Exception ex)
        {
            _schemeStatus.Text = "⚠ 删除发送方案失败：" + ex.Message;
        }
    }

    private string? Value(int index) => index < _inputs.Count ? _inputs[index].Text : null;
}
