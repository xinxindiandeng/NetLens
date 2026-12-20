namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>
/// 微信与小程序页（UI 规范 §32）：M23 模块未加载时按 §32.4 显示占位说明（不报错、不显示重试）；
/// 合规门控：未同意授权前不渲染任何环境 / 包 / 流量数据（§32.1）。
/// </summary>
internal sealed class WeChatPage
{
    /// <summary>构建微信与小程序占位页。</summary>
    public WeChatPage()
    {
        var palette = Ui.P;
        var stack = Ui.VStack(12);
        stack.Margin = new Thickness(16);

        var title = Ui.HStack(8);
        title.Children.Add(Ui.Icon("cube", 16, palette.Text));
        title.Children.Add(Ui.Text("微信与小程序", 16, palette.Text, FontWeight.SemiBold));
        title.Children.Add(Ui.Tag("模块 M23 · 未启用", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        title.Children.Add(Ui.Tag("合规状态 · 未授权", palette.TagAmberBg, palette.TagAmberFg, 10, 18, 3));
        stack.Children.Add(title);

        var env = Ui.HStack(6);
        env.Children.Add(Ui.Tag("应用抓包 · 可用", palette.TagGreenBg, palette.TagGreenFg, 10, 18, 3));
        env.Children.Add(Ui.Tag("TLS 解密 · 需 CA", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        env.Children.Add(Ui.Tag("MMTLS · 仅元数据", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        stack.Children.Add(env);

        var tabs = Ui.HStack(4);
        foreach (var label in new[] { "流量", "小程序包", "源码", "关联" })
        {
            var chip = Ui.Tag(label, palette.SurfaceAlt, palette.Muted, 10.5, 22, 999);
            chip.Opacity = 0.55;
            tabs.Children.Add(chip);
        }

        stack.Children.Add(tabs);

        var body = Ui.VStack(8);
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.Margin = new Thickness(24, 36, 24, 36);
        var iconCircle = new Border
        {
            Width = 46,
            Height = 46,
            CornerRadius = new CornerRadius(23),
            Background = palette.SurfaceAlt,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Viewbox { Width = 24, Height = 24, Child = Ui.Icon("cube", 24, palette.Muted) },
        };
        body.Children.Add(iconCircle);
        var heading = Ui.Text("微信与小程序模块未启用", 13, palette.Text, FontWeight.SemiBold);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        body.Children.Add(heading);
        var hint = new TextBlock
        {
            Text = "M23（微信与小程序）模块尚未加载，当前版本仅提供占位说明；启用后可使用「流量 / 小程序包 / 源码 / 关联」四个页签，支持 wxapkg 解包、源码查看与载荷解码。",
            FontSize = 11.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        body.Children.Add(hint);
        var compliance = new TextBlock
        {
            Text = "合规门控（§32.1）：未同意授权前不渲染任何环境 / 包 / 流量数据；仅处理自有或已授权目标，本地处理，不破解 MMTLS、不绕过证书固定，只读解包、不重打包、不执行代码。",
            FontSize = 10.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        body.Children.Add(compliance);

        stack.Children.Add(Ui.Card(body));

        Root = new Border
        {
            Background = palette.Bg,
            Child = new ScrollViewer
            {
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }
}
