namespace NetLens.UI;

using Avalonia;
using TKCode.Arc;

/// <summary>桌面宿主入口：启动 Avalonia 经典桌面生命周期，并注册 Arc 控件与主题（ADR-0001/ADR-0002）。</summary>
public static class Program
{
    /// <summary>进程入口。</summary>
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    /// <summary>构建 Avalonia 应用（测试与工具可复用）。</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .UseArc(arc => arc.UseArcControls().WithTheme(theme => theme.Appearance(ArcAppearance.System)));
}
