namespace NetLens.UI;

using System.Globalization;
using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Modification;
using NetLens.UI.Services;

/// <summary>
/// 改包 / 封包 / 回抓验证对话框（F129 部分）：对选中包做字节级改包（覆写 / 替换 / 插入 / 删除 + 协议修复），
/// 校验预览差异与修复器，再经改包引擎（SenderInject · UDP · 登记回抓期望）或发送器（UDP / TCP 载荷）封包发出，
/// 最后在会话里做回抓关联验证。所有能力都走 <see cref="PacketModifyService"/>，本类只负责控件与文本呈现。
/// </summary>
internal sealed class PacketModifyDialog : Window
{
    private readonly PacketModifyService _service;
    private readonly long _packetId;
    private readonly long _sequence;
    private readonly long? _sessionId;
    private readonly TextBox _sourceView;
    private readonly TextBox _offsetBox;
    private readonly TextBox _deleteLengthBox;
    private readonly TextBox _dataBox;
    private readonly TextBox _hostBox;
    private readonly TextBox _portBox;
    private readonly TextBox _output;
    private readonly TextBlock _summary;
    private readonly TextBlock _status;
    private readonly CheckBox _recalcLength;
    private readonly CheckBox _recalcChecksum;
    private readonly CheckBox _fixSequence;
    private readonly CheckBox _fixHttp;
    private readonly CheckBox _keepSize;
    private readonly Segmented _kind;
    private readonly Segmented _transport;
    private PacketModifySource? _source;
    private ModificationPlan? _plan;
    private ModificationValidation? _validation;
    private ModificationExecutionResult? _lastExecution;
    private CaptureMode? _sessionMode;
    private DateTimeOffset _lastSendAt;
    private bool _busy;

    /// <summary>构造改包对话框。</summary>
    /// <param name="service">改包界面服务。</param>
    /// <param name="packetId">源包 ID。</param>
    /// <param name="sequence">源包序号（标题展示）。</param>
    /// <param name="sessionId">源包所属会话 ID（回抓关联用；可空）。</param>
    /// <param name="flow">五元组文本（用于预填默认目标主机 / 端口；可空）。</param>
    public PacketModifyDialog(PacketModifyService service, long packetId, long sequence, long? sessionId, string? flow)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _packetId = packetId;
        _sequence = sequence;
        _sessionId = sessionId;
        var palette = Ui.P;
        Title = $"改包 / 封包 · 包 #{sequence}";
        Width = 860;
        Height = 780;
        MinWidth = 720;
        MinHeight = 620;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = palette.Bg;

        var (defaultHost, defaultPort) = ParseTarget(flow);
        _summary = Ui.Text($"源包 #{sequence}（ID {packetId}）· 正在读取原帧…", 11.5, palette.Text, FontWeight.SemiBold, ellipsis: true);
        _status = Ui.Text("改包只影响本次封包发出的字节，不会改写会话库里的原包。", 10.5, palette.Muted, ellipsis: true);

        _sourceView = Ui.TextArea("原帧十六进制", readOnly: true, wrap: false);
        _sourceView.Height = 132;
        _sourceView.FontSize = 10.5;

        _kind = new Segmented("patch");
        _kind.Add("patch", "覆写字节");
        _kind.Add("replace", "替换区间");
        _kind.Add("insert", "插入字节");
        _kind.Add("delete", "删除字节");

        _offsetBox = Ui.Input(watermark: "偏移，如 54 或 0x36", mono: true);
        _offsetBox.Width = 150;
        _deleteLengthBox = Ui.Input(watermark: "删除长度（替换/删除用）", mono: true);
        _deleteLengthBox.Width = 170;
        _dataBox = Ui.Input(watermark: "替换 / 插入字节（十六进制，可带空格），如 47 45 54 20", mono: true, height: 58, multiline: true);
        _dataBox.AcceptsReturn = true;

        _recalcLength = OptionCheck("重算网络长度", true);
        _recalcChecksum = OptionCheck("重算校验和", true);
        _fixSequence = OptionCheck("修复 TCP 序号", true);
        _fixHttp = OptionCheck("修复 HTTP 分帧", true);
        _keepSize = OptionCheck("保持总长度不变", false);
        var repairRow = new WrapPanel { Orientation = Orientation.Horizontal };
        repairRow.Children.Add(_recalcLength);
        repairRow.Children.Add(_recalcChecksum);
        repairRow.Children.Add(_fixSequence);
        repairRow.Children.Add(_fixHttp);
        repairRow.Children.Add(_keepSize);

        _transport = new Segmented("udp");
        _transport.Add("udp", "UDP 载荷");
        _transport.Add("tcp", "TCP 载荷");
        _hostBox = Ui.Input(defaultHost, watermark: "目标主机，如 127.0.0.1", mono: true);
        _hostBox.Width = 170;
        _portBox = Ui.Input(defaultPort > 0 ? defaultPort.ToString(CultureInfo.InvariantCulture) : string.Empty, watermark: "端口", mono: true);
        _portBox.Width = 76;

        _output = Ui.TextArea("校验预览与执行回执显示在这里", readOnly: true, wrap: false);
        _output.Height = 210;
        _output.FontSize = 10.5;

        var previewButton = ActionButton("校验预览", () => _ = RunAsync(PreviewAsync), primary: true);
        var injectButton = ActionButton("封包发送（改包引擎 · UDP · 登记回抓）", () => _ = RunAsync(InjectAsync), primary: true);
        var sendButton = ActionButton("发送改后字节（UDP / TCP 载荷）", () => _ = RunAsync(SendPayloadAsync));
        var verifyButton = ActionButton("回抓验证", () => _ = RunAsync(VerifyAsync));
        var closeButton = ActionButton("关闭", () => Close());
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(previewButton);
        actions.Children.Add(injectButton);
        actions.Children.Add(sendButton);
        actions.Children.Add(verifyButton);
        actions.Children.Add(closeButton);

        var stack = new StackPanel { Spacing = 8, Margin = new Thickness(14, 12, 14, 12) };
        stack.Children.Add(_summary);
        stack.Children.Add(SectionTitle("源包原帧（只读）"));
        stack.Children.Add(Ui.Card(_sourceView, new Thickness(6)));
        stack.Children.Add(SectionTitle("改包算子"));
        stack.Children.Add(_kind.Root);
        var offsetRow = new WrapPanel { Orientation = Orientation.Horizontal };
        offsetRow.Children.Add(Labeled("偏移", _offsetBox));
        offsetRow.Children.Add(Labeled("删除长度", _deleteLengthBox));
        stack.Children.Add(offsetRow);
        stack.Children.Add(_dataBox);
        stack.Children.Add(repairRow);
        stack.Children.Add(SectionTitle("封包目标"));
        var targetRow = new WrapPanel { Orientation = Orientation.Horizontal };
        targetRow.Children.Add(_transport.Root);
        targetRow.Children.Add(Labeled("主机", _hostBox));
        targetRow.Children.Add(Labeled("端口", _portBox));
        stack.Children.Add(targetRow);
        stack.Children.Add(actions);
        stack.Children.Add(SectionTitle("校验预览 / 执行回执 / 回抓验证"));
        stack.Children.Add(Ui.Card(_output, new Thickness(6)));
        stack.Children.Add(_status);

        var scroll = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        Content = scroll;
        Opened += async (_, _) => await LoadSourceAsync().ConfigureAwait(true);
    }

    private async Task LoadSourceAsync()
    {
        try
        {
            // 记录会话模式：封包发送回执据此提前说明“应用/代理会话回抓不会命中”，不必等用户点了回抓验证才由说明兜底。
            if (_sessionId is { } modeSessionId && modeSessionId > 0)
            {
                _sessionMode = await _service.GetSessionModeAsync(modeSessionId).ConfigureAwait(true);
            }

            var result = await _service.LoadSourceAsync(_packetId).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                _summary.Text = $"源包 #{_sequence}（ID {_packetId}）· 读取失败";
                _status.Text = result.Error?.Message ?? "无法读取源包字节。";
                return;
            }

            _source = result.Value;
            var truncated = _source.Truncated ? $"（已截断，原帧 {_source.TotalBytes} 字节）" : string.Empty;
            _summary.Text = $"源包 #{_source.Sequence}（ID {_source.PacketId}）· 原帧 {_source.Bytes.Length} 字节{truncated} · 会话 {_sessionId?.ToString(CultureInfo.InvariantCulture) ?? "未知"}";
            _sourceView.Text = HexDump(_source.Bytes, 256);
            _status.Text = "先填写算子并点「校验预览」；确认修改后帧无误再封包发送。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = $"读取源包失败：{ex.Message}";
        }
    }

    private async Task PreviewAsync()
    {
        if (!TryBuildPlan(out var request, out var error))
        {
            _status.Text = error;
            return;
        }

        var plan = await _service.PlanAsync(request!).ConfigureAwait(true);
        var validation = await _service.ValidateAsync(plan).ConfigureAwait(true);
        _plan = plan;
        _validation = validation;
        var sb = new StringBuilder();
        sb.AppendLine($"【校验预览】计划 {plan.Id:N} · 通道 {plan.Channel} · 算子 {plan.ResolvedOps.Count}");
        sb.AppendLine($"校验结果：{(validation.IsValid ? "通过" : "未通过")}{(validation.FailureCode is { Length: > 0 } code ? $"（{code}）" : string.Empty)}");
        AppendIssues(sb, validation.Issues);
        if (validation.Preview is { } preview)
        {
            sb.AppendLine($"长度：{preview.OriginalLength} → {preview.ModifiedLength}（Δ {preview.LengthDelta:+#;-#;0}）");
            if (preview.DiffSummary is { Length: > 0 } diff)
            {
                sb.AppendLine($"摘要：{diff}");
            }

            if (preview.AppliedRepairers.Count > 0)
            {
                sb.AppendLine($"已应用修复器：{string.Join(", ", preview.AppliedRepairers)}");
            }

            foreach (var change in preview.FieldChanges)
            {
                var generated = change.IsGenerated ? "（自动）" : string.Empty;
                sb.AppendLine($"  · {change.DisplayName}{generated} @{change.Offset} len={change.Length}: {change.Before} → {change.After}");
            }

            if (preview.FramedBytes is { Length: > 0 } framed)
            {
                sb.AppendLine("修改后帧（前 256 字节）：");
                sb.Append(HexDump(framed.ToArray(), 256));
            }
        }

        _output.Text = sb.ToString();
        _status.Text = validation.IsValid ? "校验通过：可封包发送。" : "校验未通过：请按问题列表调整偏移 / 字节。";
    }

    private async Task InjectAsync()
    {
        if (_plan is null || _validation is null || !_validation.IsValid)
        {
            await PreviewAsync().ConfigureAwait(true);
        }

        if (_plan is null || _validation is null || !_validation.IsValid)
        {
            _status.Text = "校验未通过，未发送。";
            return;
        }

        if (!TryParseTarget(out var target, out var targetError))
        {
            _status.Text = targetError;
            return;
        }

        var options = new ModificationExecutionOptions(
            DryRun: false,
            ArmRecapture: true,
            RecaptureWindow: TimeSpan.FromSeconds(30),
            TargetEndpoint: target);
        // 发送与抓包时间戳可能相差几毫秒：回抓扫描起点留 2 秒余量，窗口仍受 30 秒回抓期望约束。
        _lastSendAt = DateTimeOffset.UtcNow.AddSeconds(-2);
        var result = await _service.ExecuteAsync(_plan, options).ConfigureAwait(true);
        _lastExecution = result;
        var sb = new StringBuilder(_output.Text ?? string.Empty);
        sb.AppendLine();
        sb.AppendLine($"【封包发送 · 改包引擎 SenderInject（UDP）→ {target.Address}:{target.Port}】");
        sb.AppendLine($"结果：{(result.IsSuccess ? "成功" : "失败")} · 阶段 {result.Stage} · 轨迹 {result.LineageId:N}");
        if (result.Send is { } send)
        {
            sb.AppendLine($"发送：{send.SentCount} 次 / {send.BytesSent} 字节");
        }

        if (result.EmittedFrame is { Length: > 0 } emitted)
        {
            sb.AppendLine($"已发送帧 {emitted.Length} 字节（前 128 字节）：");
            sb.Append(HexDump(emitted.ToArray(), 128));
        }

        if (result.Error is { } execError)
        {
            sb.AppendLine($"错误：{execError.Code} · {execError.Message}");
        }

        if (result.IsSuccess)
        {
            sb.AppendLine("已登记回抓期望（30 秒，策略 SenderEcho）：在源会话抓包进行中回显同字节包后点「回抓验证」。");
            if (_sessionMode == CaptureMode.Application)
            {
                sb.AppendLine("提示：当前是应用定向抓包会话，回显包从分析器进程发出、不属于目标应用，不会被该会话收录，回抓验证不会命中；可用「发送改后字节」配合本地监听确认送达，或改用网卡通道（Wi-Fi 等）会话做回抓验证。");
            }
            else if (_sessionMode == CaptureMode.Proxy)
            {
                sb.AppendLine("提示：当前是 Web 代理会话，回显包不经过代理、不会被该会话收录，回抓验证不会命中；请改用网卡通道会话回抓，或用「发送改后字节」配合本地监听确认送达。");
            }
        }

        _output.Text = sb.ToString();
        _status.Text = result.IsSuccess ? $"封包已发送：{result.Stage} · 轨迹 {result.LineageId:N}" : $"封包失败：{result.Error?.Message ?? result.Stage.ToString()}";
    }

    private async Task SendPayloadAsync()
    {
        if (_validation?.Preview?.FramedBytes is not { Length: > 0 } framed)
        {
            await PreviewAsync().ConfigureAwait(true);
            framed = _validation?.Preview?.FramedBytes ?? default;
        }

        if (framed.Length == 0)
        {
            _status.Text = "没有可发送的改后字节：请先完成校验预览。";
            return;
        }

        if (!TryParseHostPort(out var host, out var port, out var error))
        {
            _status.Text = error;
            return;
        }

        var transport = _transport.Value == "tcp" ? SendTransport.Tcp : SendTransport.Udp;
        var payloadHex = Convert.ToHexString(framed.Span);
        var result = await _service.SendPayloadAsync(transport, host, port, payloadHex).ConfigureAwait(true);
        _lastSendAt = DateTimeOffset.UtcNow;
        var sb = new StringBuilder(_output.Text ?? string.Empty);
        sb.AppendLine();
        sb.AppendLine($"【发送改后字节 · 发送器 {transport} → {host}:{port}】");
        if (result.IsSuccess && result.Value is { } send)
        {
            sb.AppendLine($"结果：{(send.IsSuccess ? "成功" : "失败")} · 发送 {send.SentCount} 次 / {send.BytesSent} 字节");
        }
        else
        {
            sb.AppendLine($"结果：失败 · {result.Error?.Message ?? result.Value?.Error?.Message ?? "未知错误"}");
        }

        sb.AppendLine("提示：TCP / UDP 载荷发送不改写轨迹；如需回抓关联验证请用「封包发送（改包引擎）」。");
        _output.Text = sb.ToString();
        _status.Text = result.IsSuccess && result.Value?.IsSuccess == true ? $"已发送 {framed.Length} 字节（{transport} → {host}:{port}）" : "发送失败。";
    }

    private async Task VerifyAsync()
    {
        if (_lastExecution is not { IsSuccess: true } execution)
        {
            _status.Text = "尚未封包发送成功，无法回抓验证。";
            return;
        }

        if (_sessionId is not { } sessionId || sessionId <= 0)
        {
            _status.Text = "缺少会话 ID，无法在会话里做回抓验证。";
            return;
        }

        var verify = await _service.VerifyRecaptureAsync(execution.LineageId, sessionId, _lastSendAt).ConfigureAwait(true);
        var sb = new StringBuilder(_output.Text ?? string.Empty);
        sb.AppendLine();
        sb.AppendLine("【回抓验证】");
        sb.AppendLine($"轨迹阶段：{verify.Stage} · 回抓边 {verify.LinkCount} 条 · 剩余活跃期望 {verify.ActiveWatches} 个");
        sb.AppendLine(verify.Hits.Count == 0
            ? "未命中：请确认源会话正在抓包且回显包已落库（SenderEcho 按改后字节长度 / 指纹匹配），稍后再点一次。"
            : $"命中回抓包：{string.Join(", ", verify.Hits.Select(id => "#" + id.ToString(CultureInfo.InvariantCulture)))}");
        if (verify.Note is { Length: > 0 } note)
        {
            sb.AppendLine($"说明：{note}");
        }

        _output.Text = sb.ToString();
        _status.Text = verify.Hits.Count > 0 ? $"回抓验证命中 {verify.Hits.Count} 包 · 轨迹阶段 {verify.Stage}" : $"未命中（轨迹阶段 {verify.Stage}）";
    }

    private bool TryBuildPlan(out ModificationPlanRequest? request, out string error)
    {
        request = null;
        error = string.Empty;
        if (_source is null)
        {
            error = "源包尚未加载完成。";
            return false;
        }

        if (!PacketModifyService.TryParseOffset(_offsetBox.Text, out var offset))
        {
            error = "偏移非法：请填写非负整数（支持 0x 前缀）。";
            return false;
        }

        var kind = _kind.Value switch
        {
            "replace" => MutationKind.Replace,
            "insert" => MutationKind.Insert,
            "delete" => MutationKind.Delete,
            _ => MutationKind.PatchBytes,
        };
        var data = ParseHexBytes(_dataBox.Text);
        if (data is null)
        {
            error = "字节数据非法：请填写偶数位十六进制（可带空格）。";
            return false;
        }

        int deleteLength = 0;
        if (kind is MutationKind.Replace or MutationKind.Delete)
        {
            if (!int.TryParse(_deleteLengthBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out deleteLength) || deleteLength < 0)
            {
                error = "删除长度非法：请填写非负整数。";
                return false;
            }

            if (kind == MutationKind.Delete && deleteLength == 0)
            {
                error = "删除长度必须大于 0。";
                return false;
            }
        }

        if (kind is MutationKind.PatchBytes or MutationKind.Insert && data.Length == 0)
        {
            error = "请填写要写入的十六进制字节。";
            return false;
        }

        if (kind == MutationKind.Replace && data.Length == 0 && deleteLength == 0)
        {
            error = "替换区间需要填写字节数据或删除长度。";
            return false;
        }

        MutationOp op = kind switch
        {
            MutationKind.PatchBytes => new MutationOp(MutationKind.PatchBytes, offset, Data: data),
            MutationKind.Insert => new MutationOp(MutationKind.Insert, offset, Data: data),
            MutationKind.Delete => new MutationOp(MutationKind.Delete, offset, DeleteLength: deleteLength, Length: deleteLength),
            _ => new MutationOp(MutationKind.Replace, offset, DeleteLength: deleteLength, Data: data, Length: deleteLength),
        };
        var repair = new RepairOptions(
            RecalcNetworkLengths: _recalcLength.IsChecked == true,
            RecalcChecksums: _recalcChecksum.IsChecked == true,
            FixTcpSequence: _fixSequence.IsChecked == true,
            FixHttpFraming: _fixHttp.IsChecked == true,
            AllowTlsRecordResize: false,
            KeepSize: _keepSize.IsChecked == true,
            DryRun: true);
        request = new ModificationPlanRequest(
            SessionId: _sessionId,
            SourcePacketId: _packetId,
            SourceExchangeId: null,
            Plane: MutationPlane.RawPacket,
            Channel: ModificationChannel.SenderInject,
            Ops: [op],
            Repair: repair,
            Notes: $"UI 改包：{kind} @{offset}",
            ArmRecapture: true);
        return true;
    }

    private bool TryParseTarget(out Endpoint endpoint, out string error)
    {
        endpoint = default;
        error = string.Empty;
        if (!TryParseHostPort(out var host, out var port, out error))
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var address))
        {
            endpoint = new Endpoint(address, port);
            return true;
        }

        try
        {
            var addresses = Dns.GetHostAddresses(host);
            if (addresses.Length == 0)
            {
                error = $"目标主机无法解析：{host}";
                return false;
            }

            endpoint = new Endpoint(addresses[0], port);
            return true;
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
        {
            error = $"目标主机无法解析：{host}（{ex.Message}）";
            return false;
        }
    }

    private bool TryParseHostPort(out string host, out int port, out string error)
    {
        host = _hostBox.Text?.Trim() ?? string.Empty;
        port = 0;
        error = string.Empty;
        if (host.Length == 0)
        {
            error = "请填写目标主机。";
            return false;
        }

        if (!int.TryParse(_portBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
        {
            error = "目标端口非法：请填写 1–65535。";
            return false;
        }

        return true;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = $"操作失败：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    private static byte[]? ParseHexBytes(string? text)
    {
        var compact = PacketModifyService.CompactHex(text);
        if (compact.Length == 0)
        {
            return [];
        }

        if (compact.Length % 2 != 0)
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(compact);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static (string Host, int Port) ParseTarget(string? flow)
    {
        if (string.IsNullOrWhiteSpace(flow))
        {
            return ("127.0.0.1", 0);
        }

        var arrow = flow.LastIndexOf("->", StringComparison.Ordinal);
        var destination = arrow >= 0 ? flow[(arrow + 2)..].Trim() : flow.Trim();
        var colon = destination.LastIndexOf(':');
        if (colon <= 0)
        {
            return ("127.0.0.1", 0);
        }

        var host = destination[..colon].Trim().Trim('[', ']');
        return int.TryParse(destination[(colon + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            ? (host, port)
            : (host, 0);
    }

    private static string HexDump(byte[] bytes, int max)
    {
        var take = Math.Min(bytes.Length, max);
        var sb = new StringBuilder();
        for (var off = 0; off < take; off += 16)
        {
            var lineLength = Math.Min(16, take - off);
            sb.Append(off.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
            for (var i = 0; i < 16; i++)
            {
                sb.Append(i < lineLength ? bytes[off + i].ToString("X2", CultureInfo.InvariantCulture) : "  ");
                sb.Append(i == 7 ? "  " : " ");
            }

            sb.Append(" |");
            for (var i = 0; i < lineLength; i++)
            {
                var b = bytes[off + i];
                sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }

            sb.AppendLine("|");
        }

        if (bytes.Length > max)
        {
            sb.AppendLine($"… 共 {bytes.Length} 字节（仅显示前 {max} 字节）");
        }

        return sb.ToString();
    }

    private static void AppendIssues(StringBuilder sb, IReadOnlyList<ModificationIssue> issues)
    {
        foreach (var issue in issues)
        {
            var offset = issue.Offset is { } o ? $" @{o}" : string.Empty;
            var hint = issue.Hint is { Length: > 0 } h ? $" · 建议：{h}" : string.Empty;
            sb.AppendLine($"  [{issue.Severity}] {issue.Code}：{issue.Message}{offset}{hint}");
        }
    }

    private static Border ActionButton(string text, Action onClick, bool primary = false)
    {
        var palette = Ui.P;
        var button = Ui.Clickable(
            Ui.Text(text, 11, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : null),
            onClick,
            bg: primary ? palette.Accent : palette.Surface,
            hover: primary ? palette.Accent : palette.Hover,
            border: primary ? null : palette.Border,
            radius: 4,
            padding: new Thickness(12, 5, 12, 5));
        button.Margin = new Thickness(0, 0, 6, 6);
        return button;
    }

    private static StackPanel Labeled(string label, Control control)
    {
        var palette = Ui.P;
        var stack = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 10, 0) };
        stack.Children.Add(Ui.Text(label, 10, palette.Muted));
        stack.Children.Add(control);
        return stack;
    }

    private static TextBlock SectionTitle(string text) => Ui.Text(text, 10.5, Ui.P.Muted, FontWeight.SemiBold);

    private static CheckBox OptionCheck(string text, bool initial)
    {
        var palette = Ui.P;
        return new CheckBox
        {
            Content = text,
            IsChecked = initial,
            FontSize = 11,
            Foreground = palette.Text,
            Margin = new Thickness(0, 0, 10, 0),
            MinHeight = 0,
            Padding = new Thickness(4, 2, 4, 2),
        };
    }

    /// <summary>分段选择条（与筛选栏 chip 同风格；不依赖原生 ComboBox 主题）。</summary>
    private sealed class Segmented
    {
        private readonly StackPanel _row = Ui.HStack(6);
        private readonly Action<string>? _changed;
        private readonly List<(string Value, Border Root, TextBlock Label)> _items = [];

        public Segmented(string initial, Action<string>? changed = null)
        {
            Value = initial;
            _changed = changed;
        }

        public string Value { get; private set; }

        public Control Root => _row;

        public void Add(string value, string label)
        {
            var palette = Ui.P;
            var text = Ui.Text(label, 11, palette.Text);
            var border = new Border
            {
                Child = text,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 4, 10, 4),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            border.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                Select(value);
                e.Handled = true;
            };
            _items.Add((value, border, text));
            _row.Children.Add(border);
            Apply();
        }

        private void Select(string value)
        {
            if (Value == value)
            {
                return;
            }

            Value = value;
            Apply();
            _changed?.Invoke(value);
        }

        private void Apply()
        {
            var palette = Ui.P;
            foreach (var (value, root, text) in _items)
            {
                var on = value == Value;
                root.Background = on ? palette.Accent : palette.Surface;
                root.BorderBrush = on ? palette.Accent : palette.Border;
                text.Foreground = on ? palette.AccentFg : palette.Text;
                text.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }
    }
}
