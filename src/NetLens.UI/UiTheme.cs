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
    public IBrush Bg { get; set; } = Brushes.Transparent;

    /// <summary>卡片/表格表面。</summary>
    public IBrush Surface { get; set; } = Brushes.Transparent;

    /// <summary>次级表面（侧栏、表头、筛选栏）。</summary>
    public IBrush SurfaceAlt { get; set; } = Brushes.Transparent;

    /// <summary>正文色。</summary>
    public IBrush Text { get; set; } = Brushes.Transparent;

    /// <summary>次要文字色。</summary>
    public IBrush Muted { get; set; } = Brushes.Transparent;

    /// <summary>描边色。</summary>
    public IBrush Border { get; set; } = Brushes.Transparent;

    /// <summary>分隔线色。</summary>
    public IBrush Divider { get; set; } = Brushes.Transparent;

    /// <summary>主色。</summary>
    public IBrush Accent { get; set; } = Brushes.Transparent;

    /// <summary>主色上的前景色。</summary>
    public IBrush AccentFg { get; set; } = Brushes.Transparent;

    /// <summary>主色浅底（选中标签、激活页签）。</summary>
    public IBrush AccentSoft { get; set; } = Brushes.Transparent;

    /// <summary>主色文字。</summary>
    public IBrush AccentText { get; set; } = Brushes.Transparent;

    /// <summary>列表选中行底色。</summary>
    public IBrush Selected { get; set; } = Brushes.Transparent;

    /// <summary>透明画刷（无底色）。</summary>
    public IBrush Transparent { get; } = Brushes.Transparent;

    /// <summary>悬停底色（约 8% 中性色叠加）。</summary>
    public IBrush Hover { get; set; } = Brushes.Transparent;

    /// <summary>模态遮罩（命令面板 / 对话框背后的半透明蒙层）。</summary>
    public IBrush Overlay { get; set; } = Brushes.Transparent;

    /// <summary>成功/放行前景。</summary>
    public IBrush OkFg { get; set; } = Brushes.Transparent;

    /// <summary>成功/放行底色。</summary>
    public IBrush OkBg { get; set; } = Brushes.Transparent;

    /// <summary>高亮/信息前景。</summary>
    public IBrush HiFg { get; set; } = Brushes.Transparent;

    /// <summary>高亮/信息底色。</summary>
    public IBrush HiBg { get; set; } = Brushes.Transparent;

    /// <summary>提示前景。</summary>
    public IBrush InfFg { get; set; } = Brushes.Transparent;

    /// <summary>提示底色。</summary>
    public IBrush InfBg { get; set; } = Brushes.Transparent;

    /// <summary>未知前景。</summary>
    public IBrush UnkFg { get; set; } = Brushes.Transparent;

    /// <summary>未知底色。</summary>
    public IBrush UnkBg { get; set; } = Brushes.Transparent;

    /// <summary>异常前景。</summary>
    public IBrush BadFg { get; set; } = Brushes.Transparent;

    /// <summary>异常底色。</summary>
    public IBrush BadBg { get; set; } = Brushes.Transparent;

    /// <summary>迟到前景。</summary>
    public IBrush LateFg { get; set; } = Brushes.Transparent;

    /// <summary>迟到底色。</summary>
    public IBrush LateBg { get; set; } = Brushes.Transparent;

    /// <summary>蓝系标签底色。</summary>
    public IBrush TagBlueBg { get; set; } = Brushes.Transparent;

    /// <summary>蓝系标签前景。</summary>
    public IBrush TagBlueFg { get; set; } = Brushes.Transparent;

    /// <summary>绿系标签底色。</summary>
    public IBrush TagGreenBg { get; set; } = Brushes.Transparent;

    /// <summary>绿系标签前景。</summary>
    public IBrush TagGreenFg { get; set; } = Brushes.Transparent;

    /// <summary>琥珀系标签底色。</summary>
    public IBrush TagAmberBg { get; set; } = Brushes.Transparent;

    /// <summary>琥珀系标签前景。</summary>
    public IBrush TagAmberFg { get; set; } = Brushes.Transparent;

    /// <summary>紫系标签底色。</summary>
    public IBrush TagPurpleBg { get; set; } = Brushes.Transparent;

    /// <summary>紫系标签前景。</summary>
    public IBrush TagPurpleFg { get; set; } = Brushes.Transparent;

    /// <summary>灰蓝系标签底色。</summary>
    public IBrush TagSlateBg { get; set; } = Brushes.Transparent;

    /// <summary>灰蓝系标签前景。</summary>
    public IBrush TagSlateFg { get; set; } = Brushes.Transparent;

    /// <summary>红系标签底色。</summary>
    public IBrush TagRedBg { get; set; } = Brushes.Transparent;

    /// <summary>红系标签前景。</summary>
    public IBrush TagRedFg { get; set; } = Brushes.Transparent;
}

/// <summary>强调色预设（原型 <c>ACCENT_PRESETS</c>：平台默认 + 海洋蓝 / 靛蓝 / 青碧 / 琥珀 / 玫红 / 紫罗兰，亮暗各一套）。</summary>
/// <param name="Id">预设 id（空串 = 平台默认）。</param>
/// <param name="Name">显示名。</param>
/// <param name="Light">亮色覆盖（accent / accentFg / accentSoft / accentText / selected），默认项为 null。</param>
/// <param name="Dark">暗色覆盖，默认项为 null。</param>
internal sealed record UiAccentPreset(string Id, string Name, string[]? Light, string[]? Dark);

/// <summary>令牌选择器：按当前主题变体返回亮/暗调色板（叠加强调色预设）。</summary>
internal static class UiTheme
{
    /// <summary>强调色预设（与原型 <c>docs/ui-prototype/js/data/tokens.js</c> 的 <c>ACCENT_PRESETS</c> 同步；青碧亮色主色为令牌 v3.0 校正值）。</summary>
    public static readonly IReadOnlyList<UiAccentPreset> AccentPresets =
    [
        new("", "平台默认", null, null),
        new("blue", "海洋蓝",
            ["#2563EB", "#FFFFFF", "#E8EEFD", "#1D4ED8", "#DCE7FD"],
            ["#6EA8FF", "#0B1B33", "#1C2B45", "#9CC0FF", "#213A5C"]),
        new("indigo", "靛蓝",
            ["#4F46E5", "#FFFFFF", "#ECEBFD", "#4338CA", "#E0DFFC"],
            ["#8B8CF8", "#14123A", "#23224A", "#B3B4FF", "#2B2A5C"]),
        new("teal", "青碧",
            ["#0F766E", "#FFFFFF", "#E0F4F1", "#0F766E", "#D2EEE9"],
            ["#2DD4BF", "#052E2B", "#12332F", "#5EEAD4", "#16403B"]),
        new("amber", "琥珀",
            ["#B45309", "#FFFFFF", "#FDF0DD", "#92400E", "#FBE7C8"],
            ["#F5B24C", "#3A2503", "#3A2E16", "#F8CC7A", "#4A3A1B"]),
        new("rose", "玫红",
            ["#BE123C", "#FFFFFF", "#FCE7EC", "#9F1239", "#FAD7DF"],
            ["#FB7185", "#3B0713", "#3A1E26", "#FDA4AF", "#4A2530"]),
        new("violet", "紫罗兰",
            ["#7C3AED", "#FFFFFF", "#EFE8FD", "#6D28D9", "#E6DBFB"],
            ["#A78BFA", "#1E123D", "#2C2445", "#C4B5FD", "#382C55"]),
    ];

    private static readonly UiPalette LightBase = new()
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
        Overlay = AlphaBrush(0x66, 0, 0, 0),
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

    private static readonly UiPalette DarkBase = new()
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
        Overlay = AlphaBrush(0x99, 0, 0, 0),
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

    private static readonly object Sync = new();
    private static UiPalette? _light;
    private static UiPalette? _dark;
    private static string _builtAccent = string.Empty;
    private static string? _accentId;

    /// <summary>当前强调色预设 id（空串 = 平台默认）；首次读取从 <c>%LOCALAPPDATA%/NetLens/ui-accent.txt</c> 载入。</summary>
    public static string AccentId
    {
        get
        {
            lock (Sync)
            {
                return _accentId ??= LoadAccentId();
            }
        }
    }

    /// <summary>切换强调色预设并落盘（下一次 <see cref="Palette"/> 读取生效；窗口需重建以刷新手写控件）。</summary>
    /// <param name="id">预设 id（未知值回落到平台默认）。</param>
    public static void SetAccent(string id)
    {
        var normalized = AccentPresets.Any(preset => string.Equals(preset.Id, id, StringComparison.Ordinal)) ? id : string.Empty;
        lock (Sync)
        {
            _accentId = normalized;
            SaveAccentId(normalized);
        }
    }

    /// <summary>按 id 取预设（未知 id 返回平台默认项）。</summary>
    /// <param name="id">预设 id。</param>
    public static UiAccentPreset AccentPreset(string id) =>
        AccentPresets.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.Ordinal)) ?? AccentPresets[0];

    /// <summary>当前是否暗色主题（无 Avalonia 应用时按亮色处理，便于单元测试与视图模型读取）。</summary>
    public static bool IsDark
    {
        get
        {
            try
            {
                return Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>当前调色板（无 Avalonia 应用时按亮色处理，便于单元测试）。</summary>
    public static UiPalette Palette
    {
        get
        {
            var dark = IsDark;

            lock (Sync)
            {
                EnsureBuilt(AccentId);
                return dark ? _dark! : _light!;
            }
        }
    }

    /// <summary>亮色调色板（测试与对比用）。</summary>
    public static UiPalette Light => Resolve(false, AccentId);

    /// <summary>暗色调色板。</summary>
    public static UiPalette Dark => Resolve(true, AccentId);

    private static void EnsureBuilt(string accentId)
    {
        if (string.Equals(_builtAccent, accentId, StringComparison.Ordinal) && _light is not null && _dark is not null)
        {
            return;
        }

        _light = Resolve(false, accentId);
        _dark = Resolve(true, accentId);
        _builtAccent = accentId;
    }

    private static UiPalette Resolve(bool dark, string accentId)
    {
        var source = dark ? DarkBase : LightBase;
        var palette = new UiPalette
        {
            Bg = source.Bg,
            Surface = source.Surface,
            SurfaceAlt = source.SurfaceAlt,
            Text = source.Text,
            Muted = source.Muted,
            Border = source.Border,
            Divider = source.Divider,
            Accent = source.Accent,
            AccentFg = source.AccentFg,
            AccentSoft = source.AccentSoft,
            AccentText = source.AccentText,
            Selected = source.Selected,
            Hover = source.Hover,
            Overlay = source.Overlay,
            OkFg = source.OkFg,
            OkBg = source.OkBg,
            HiFg = source.HiFg,
            HiBg = source.HiBg,
            InfFg = source.InfFg,
            InfBg = source.InfBg,
            UnkFg = source.UnkFg,
            UnkBg = source.UnkBg,
            BadFg = source.BadFg,
            BadBg = source.BadBg,
            LateFg = source.LateFg,
            LateBg = source.LateBg,
            TagBlueBg = source.TagBlueBg,
            TagBlueFg = source.TagBlueFg,
            TagGreenBg = source.TagGreenBg,
            TagGreenFg = source.TagGreenFg,
            TagAmberBg = source.TagAmberBg,
            TagAmberFg = source.TagAmberFg,
            TagPurpleBg = source.TagPurpleBg,
            TagPurpleFg = source.TagPurpleFg,
            TagSlateBg = source.TagSlateBg,
            TagSlateFg = source.TagSlateFg,
            TagRedBg = source.TagRedBg,
            TagRedFg = source.TagRedFg,
        };
        var preset = AccentPreset(accentId);
        var ov = dark ? preset.Dark : preset.Light;
        if (ov is { Length: 5 })
        {
            palette.Accent = Brush(ov[0]);
            palette.AccentFg = Brush(ov[1]);
            palette.AccentSoft = Brush(ov[2]);
            palette.AccentText = Brush(ov[3]);
            palette.Selected = Brush(ov[4]);
        }

        return palette;
    }

    private static string AccentFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetLens",
        "ui-accent.txt");

    private static string LoadAccentId()
    {
        try
        {
            var path = AccentFilePath;
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            var id = File.ReadAllText(path).Trim();
            return AccentPresets.Any(preset => string.Equals(preset.Id, id, StringComparison.Ordinal)) ? id : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static void SaveAccentId(string id)
    {
        try
        {
            var path = AccentFilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 偏好落盘失败不影响本次运行（下次启动回到平台默认）。
        }
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    private static SolidColorBrush AlphaBrush(byte alpha, byte r, byte g, byte b) => new(Color.FromArgb(alpha, r, g, b));
}
