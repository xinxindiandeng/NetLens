namespace NetLens.UI;

using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

/// <summary>
/// 桌面端设计令牌（来源：<c>design/tokens/platform-tokens.json</c> 的 Windows 平台亮/暗两套，
/// 与 <c>docs/ui-prototype/js/data/tokens.js</c> 的 <c>TOKENS.windows</c> / <c>STATUS</c> 对齐）。
/// 视图只从这里取色，不写十六进制字面量（UI 规范 §23.6 / §30.5）。
/// </summary>
internal sealed class UiPalette
{
    /// <summary>窗口底色。</summary>
    public required IBrush Bg { get; init; }

    /// <summary>卡片/表格表面。</summary>
    public required IBrush Surface { get; init; }

    /// <summary>次级表面（侧栏、表头、筛选栏）。</summary>
    public required IBrush SurfaceAlt { get; init; }

    /// <summary>正文色。</summary>
    public required IBrush Text { get; init; }

    /// <summary>次要文字色。</summary>
    public required IBrush Muted { get; init; }

    /// <summary>描边色。</summary>
    public required IBrush Border { get; init; }

    /// <summary>分隔线色。</summary>
    public required IBrush Divider { get; init; }

    /// <summary>主色。</summary>
    public required IBrush Accent { get; init; }

    /// <summary>主色上的前景色。</summary>
    public required IBrush AccentFg { get; init; }

    /// <summary>主色浅底（选中标签、激活页签）。</summary>
    public required IBrush AccentSoft { get; init; }

    /// <summary>主色文字。</summary>
    public required IBrush AccentText { get; init; }

    /// <summary>列表选中行底色。</summary>
    public required IBrush Selected { get; init; }

    /// <summary>透明画刷（无底色）。</summary>
    public IBrush Transparent { get; } = Brushes.Transparent;

    /// <summary>悬停底色（约 8% 中性色叠加）。</summary>
    public required IBrush Hover { get; init; }

    /// <summary>成功/放行前景。</summary>
    public required IBrush OkFg { get; init; }

    /// <summary>成功/放行底色。</summary>
    public required IBrush OkBg { get; init; }

    /// <summary>高亮/信息前景。</summary>
    public required IBrush HiFg { get; init; }

    /// <summary>高亮/信息底色。</summary>
    public required IBrush HiBg { get; init; }

    /// <summary>提示前景。</summary>
    public required IBrush InfFg { get; init; }

    /// <summary>提示底色。</summary>
    public required IBrush InfBg { get; init; }

    /// <summary>未知前景。</summary>
    public required IBrush UnkFg { get; init; }

    /// <summary>未知底色。</summary>
    public required IBrush UnkBg { get; init; }

    /// <summary>异常前景。</summary>
    public required IBrush BadFg { get; init; }

    /// <summary>异常底色。</summary>
    public required IBrush BadBg { get; init; }

    /// <summary>迟到前景。</summary>
    public required IBrush LateFg { get; init; }

    /// <summary>迟到底色。</summary>
    public required IBrush LateBg { get; init; }

    /// <summary>蓝系标签底色。</summary>
    public required IBrush TagBlueBg { get; init; }

    /// <summary>蓝系标签前景。</summary>
    public required IBrush TagBlueFg { get; init; }

    /// <summary>绿系标签底色。</summary>
    public required IBrush TagGreenBg { get; init; }

    /// <summary>绿系标签前景。</summary>
    public required IBrush TagGreenFg { get; init; }

    /// <summary>琥珀系标签底色。</summary>
    public required IBrush TagAmberBg { get; init; }

    /// <summary>琥珀系标签前景。</summary>
    public required IBrush TagAmberFg { get; init; }

    /// <summary>紫系标签底色。</summary>
    public required IBrush TagPurpleBg { get; init; }

    /// <summary>紫系标签前景。</summary>
    public required IBrush TagPurpleFg { get; init; }

    /// <summary>灰蓝系标签底色。</summary>
    public required IBrush TagSlateBg { get; init; }

    /// <summary>灰蓝系标签前景。</summary>
    public required IBrush TagSlateFg { get; init; }

    /// <summary>红系标签底色。</summary>
    public required IBrush TagRedBg { get; init; }

    /// <summary>红系标签前景。</summary>
    public required IBrush TagRedFg { get; init; }
}

/// <summary>令牌选择器：按当前主题变体返回亮/暗调色板。</summary>
internal static class UiTheme
{
    private static readonly UiPalette LightPalette = new()
    {
        Bg = Brush("#F3F3F3"),
        Surface = Brush("#FFFFFF"),
        SurfaceAlt = Brush("#F9F9F9"),
        Text = Brush("#1B1B1B"),
        Muted = Brush("#5D5D5D"),
        Border = Brush("#E0E0E0"),
        Divider = Brush("#EDEDED"),
        Accent = Brush("#0067C0"),
        AccentFg = Brush("#FFFFFF"),
        AccentSoft = Brush("#E6F1FB"),
        AccentText = Brush("#005A9E"),
        Selected = Brush("#CFE6F8"),
        Hover = Brush("#14000000"),
        OkFg = Brush("#1A7F37"),
        OkBg = Brush("#E3F4E8"),
        HiFg = Brush("#1D4ED8"),
        HiBg = Brush("#E7EEFF"),
        InfFg = Brush("#92400E"),
        InfBg = Brush("#FFF1D6"),
        UnkFg = Brush("#5B6573"),
        UnkBg = Brush("#ECEFF3"),
        BadFg = Brush("#B42318"),
        BadBg = Brush("#FDE8E6"),
        LateFg = Brush("#8A5A00"),
        LateBg = Brush("#FFF4D6"),
        TagBlueBg = AlphaBrush(0x29, 0x3B, 0x82, 0xF6),
        TagBlueFg = Brush("#2563EB"),
        TagGreenBg = AlphaBrush(0x29, 0x10, 0xB9, 0x81),
        TagGreenFg = Brush("#0F9D76"),
        TagAmberBg = AlphaBrush(0x2E, 0xF5, 0x9E, 0x0B),
        TagAmberFg = Brush("#B45309"),
        TagPurpleBg = AlphaBrush(0x29, 0x8B, 0x5C, 0xF6),
        TagPurpleFg = Brush("#7C3AED"),
        TagSlateBg = AlphaBrush(0x29, 0x64, 0x74, 0x8B),
        TagSlateFg = Brush("#475569"),
        TagRedBg = AlphaBrush(0x24, 0xEF, 0x44, 0x44),
        TagRedFg = Brush("#DC2626"),
    };

    private static readonly UiPalette DarkPalette = new()
    {
        Bg = Brush("#202020"),
        Surface = Brush("#2B2B2B"),
        SurfaceAlt = Brush("#272727"),
        Text = Brush("#FFFFFF"),
        Muted = Brush("#C7C7C7"),
        Border = Brush("#3D3D3D"),
        Divider = Brush("#363636"),
        Accent = Brush("#4CC2FF"),
        AccentFg = Brush("#00263D"),
        AccentSoft = Brush("#1F3342"),
        AccentText = Brush("#7FD3FF"),
        Selected = Brush("#263D4F"),
        Hover = Brush("#1AFFFFFF"),
        OkFg = Brush("#5FD68A"),
        OkBg = Brush("#1C3326"),
        HiFg = Brush("#8AB4FF"),
        HiBg = Brush("#1B2A45"),
        InfFg = Brush("#F2C15C"),
        InfBg = Brush("#3A2E16"),
        UnkFg = Brush("#A9B3C0"),
        UnkBg = Brush("#2A2E35"),
        BadFg = Brush("#FF8A80"),
        BadBg = Brush("#3B1F1D"),
        LateFg = Brush("#F5C95C"),
        LateBg = Brush("#3A2F16"),
        TagBlueBg = AlphaBrush(0x29, 0x3B, 0x82, 0xF6),
        TagBlueFg = Brush("#8AB4FF"),
        TagGreenBg = AlphaBrush(0x29, 0x10, 0xB9, 0x81),
        TagGreenFg = Brush("#5FD68A"),
        TagAmberBg = AlphaBrush(0x2E, 0xF5, 0x9E, 0x0B),
        TagAmberFg = Brush("#F2C15C"),
        TagPurpleBg = AlphaBrush(0x29, 0x8B, 0x5C, 0xF6),
        TagPurpleFg = Brush("#B69CFF"),
        TagSlateBg = AlphaBrush(0x29, 0x64, 0x74, 0x8B),
        TagSlateFg = Brush("#A9B3C0"),
        TagRedBg = AlphaBrush(0x24, 0xEF, 0x44, 0x44),
        TagRedFg = Brush("#FF8A80"),
    };

    /// <summary>当前调色板（无 Avalonia 应用时按亮色处理，便于单元测试）。</summary>
    public static UiPalette Palette
    {
        get
        {
            try
            {
                var variant = Application.Current?.ActualThemeVariant;
                return variant == ThemeVariant.Dark ? DarkPalette : LightPalette;
            }
            catch (InvalidOperationException)
            {
                return LightPalette;
            }
        }
    }

    /// <summary>亮色调色板（测试与对比用）。</summary>
    public static UiPalette Light => LightPalette;

    /// <summary>暗色调色板。</summary>
    public static UiPalette Dark => DarkPalette;

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    private static SolidColorBrush AlphaBrush(byte alpha, byte r, byte g, byte b) => new(Color.FromArgb(alpha, r, g, b));
}
