namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using NetLens.Kernel.Composition;

/// <summary>Avalonia 应用：构建桌面组合根并打开主窗口（数据库路径支持 <c>--db</c>）；外观由 Program 里的 Arc 主题负责。</summary>
public sealed class App : Application
{
    private ComponentGraph? _graph;

    /// <inheritdoc />
    public override void Initialize()
    {
        // 视图全部用 C# 构建控件树（ADR-0001）；Arc 主题在 Program.BuildAvaloniaApp 里注册，
        // 这里保留 Fluent 让未替换的 Avalonia 原生控件仍有基础样式（ADR-0002 第 3 条）。
        Styles.Add(new FluentTheme());
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var databasePath = AppComposition.ParseDatabaseArgument(desktop.Args ?? []);
            _graph = AppComposition.Build(databasePath);
            _ = NetLens.Modules.Knowledge.Geo.GeoIpDatabase.WarmupAsync();
            desktop.MainWindow = new MainWindow(_graph.Get<ShellChromeViewModel>(), _graph.Get<Services.UiServices>());
            desktop.ShutdownRequested += (_, _) =>
            {
                _graph?.Dispose();
                _graph = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
