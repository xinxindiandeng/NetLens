namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using NetLens.Kernel.Errors;
using NetLens.Services.Tls;
using NetLens.UI.Services;
using FontWeight = Avalonia.Media.FontWeight;

/// <summary>
/// TLS 证书链窗口（acme.tls-tools 插件本体）：按线上顺序列出一张或多张证书的解析结果，
/// 支持复制 PEM 与导出 .pem 文件；不联网校验证书链与信任状态。
/// </summary>
internal sealed class TlsCertificateChainWindow : Window
{
    private readonly MainWindow _host;
    private readonly IReadOnlyList<TlsCertificateInfo> _chain;

    /// <summary>构造证书链窗口。</summary>
    /// <param name="host">主窗口（剪贴板、保存框、通知与窗口宿主）。</param>
    /// <param name="chain">解析出的证书链（叶证书在前）。</param>
    public TlsCertificateChainWindow(MainWindow host, IReadOnlyList<TlsCertificateInfo> chain)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(chain);
        _host = host;
        _chain = chain;
        Title = $"TLS 证书链（{chain.Count} 张）· acme.tls-tools";
        Width = 780;
        Height = 620;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.P.Bg;
        Content = BuildContent();
    }

    /// <summary>以主窗口为属主打开证书链窗口。</summary>
    /// <param name="host">主窗口。</param>
    /// <param name="chain">解析出的证书链。</param>
    public static void Show(MainWindow host, IReadOnlyList<TlsCertificateInfo> chain)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(chain);
        if (chain.Count == 0)
        {
            return;
        }

        new TlsCertificateChainWindow(host, chain).Show(host);
    }

    private Grid BuildContent()
    {
        var palette = Ui.P;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(14, 12, 14, 8),
        };
        var title = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Ui.Text($"TLS 证书链 · 共 {_chain.Count} 张", 13, palette.Text, FontWeight.SemiBold));
        title.Children.Add(Ui.Text("acme.tls-tools 插件 · 从 Certificate 握手解析（叶证书在前，不联网校验信任链）", 10.5, palette.Muted));
        Grid.SetColumn(title, 0);
        header.Children.Add(title);

        var copyButton = Button("复制 PEM", () => _ = _host.RunSafeAsync(CopyPemAsync), primary: false);
        Grid.SetColumn(copyButton, 1);
        header.Children.Add(copyButton);

        var exportButton = Button("导出 PEM…", () => _ = _host.RunSafeAsync(ExportAsync), primary: true);
        Grid.SetColumn(exportButton, 2);
        header.Children.Add(exportButton);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var cards = new StackPanel { Spacing = 10, Margin = new Thickness(14, 4, 14, 10) };
        for (var i = 0; i < _chain.Count; i++)
        {
            cards.Children.Add(BuildCard(i, _chain[i]));
        }

        var scroll = new ScrollViewer
        {
            Content = cards,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var footer = new Border
        {
            Background = palette.SurfaceAlt,
            BorderBrush = palette.Divider,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 8),
            Child = Ui.Text("提示：PEM 由 DER 重新编码；若包中只有 TLS 1.3 加密握手，无法从此包还原证书。", 10.5, palette.Muted),
        };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        return root;
    }

    private static Border BuildCard(int index, TlsCertificateInfo info)
    {
        var palette = Ui.P;
        var body = new StackPanel { Spacing = 8 };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        head.Children.Add(Ui.Text($"#{index + 1}", 11, palette.AccentText, FontWeight.SemiBold, mono: true));
        head.Children.Add(Ui.Text(index == 0 ? "叶证书" : "中间 / 根证书", 10.5, palette.Muted));
        if (info.IsCa)
        {
            head.Children.Add(Ui.CcTag("CA", "blue"));
        }

        if (info.NotAfter < DateTimeOffset.UtcNow)
        {
            head.Children.Add(Ui.Tag("已过期", palette.TagRedBg, palette.TagRedFg, 8.5, 14, 3));
        }

        body.Children.Add(head);

        var rows = new (string Label, string Value)[]
        {
            ("主题", info.Subject),
            ("颁发者", info.Issuer),
            ("序列号", info.SerialNumber),
            ("生效时间", info.NotBefore.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", System.Globalization.CultureInfo.InvariantCulture)),
            ("过期时间", info.NotAfter.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", System.Globalization.CultureInfo.InvariantCulture)),
            ("签名算法", info.SignatureAlgorithm),
            ("公钥", info.PublicKey),
            ("SAN", info.SubjectAlternativeNames),
            ("SHA-256", info.Sha256Fingerprint),
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions(string.Join(',', Enumerable.Repeat("Auto", rows.Length))),
            ColumnSpacing = 12,
            RowSpacing = 4,
        };
        for (var i = 0; i < rows.Length; i++)
        {
            var label = Ui.Text(rows[i].Label, 10.5, palette.Muted);
            Grid.SetRow(label, i);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var value = Ui.Text(rows[i].Value, 10.5, palette.Text, mono: true, ellipsis: true);
            value.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
            ToolTip.SetTip(value, rows[i].Value);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
        }

        body.Children.Add(grid);
        return Ui.Card(body, new Thickness(12));
    }

    private static Border Button(string text, Action onClick, bool primary)
    {
        var palette = Ui.P;
        var content = Ui.Text(text, 11, primary ? palette.AccentFg : palette.Text, primary ? FontWeight.SemiBold : FontWeight.Normal);
        return Ui.Clickable(
            content,
            onClick,
            bg: primary ? palette.Accent : palette.Surface,
            hover: primary ? palette.Accent : palette.Hover,
            border: primary ? null : palette.Border,
            radius: 5,
            padding: new Thickness(10, 5, 10, 5));
    }

    private async Task CopyPemAsync()
    {
        var pem = TlsCertificateChain.ToPem(_chain);
        await _host.CopyAsync(pem).ConfigureAwait(true);
        _host.Notifications.Show(UiNotificationLevel.Success, LogEvents.TlsCertificateChain, $"已复制 {_chain.Count} 张证书的 PEM");
    }

    private async Task ExportAsync()
    {
        var pem = TlsCertificateChain.ToPem(_chain);
        var path = await _host.SaveTextFileAsync("导出证书 PEM（.pem）", [".pem"], pem).ConfigureAwait(true);
        if (path is not null)
        {
            _host.Notifications.Show(UiNotificationLevel.Success, LogEvents.TlsCertificateChain, $"已导出 {_chain.Count} 张证书的 PEM：{path}");
        }
    }
}
