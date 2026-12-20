namespace NetLens.UI;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using TKCode.Arc;
using ArcTabItem = TKCode.Arc.TabItem;

/// <summary>
/// 主窗口（ADR-0001/ADR-0002：视图零业务逻辑）：Arc <c>Tabs</c> 分三页（实时抓包 / 会话与包 / 工具箱）+ 统一状态栏。
/// 交互只做三件事：绑定命令、把选择事件转发给视图模型、用 500ms 定时器驱动抓包页的增量拉取。
/// </summary>
public sealed class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly DispatcherTimer _pollTimer;

    /// <summary>构造主窗口并绑定外壳视图模型。</summary>
    /// <param name="shell">外壳视图模型（组合根解析）。</param>
    public MainWindow(ShellViewModel shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _shell = shell;
        DataContext = shell;
        Title = "NetLens 网络包分析";
        Width = 1320;
        Height = 860;
        MinWidth = 1024;
        MinHeight = 640;
        Content = BuildContent();

        // 抓包进行中每 500ms 拉一次新包：抓包线程只计数，表格更新永远在 UI 线程
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _pollTimer.Tick += async (_, _) => await RunPollAsync();
        Loaded += async (_, _) =>
        {
            _pollTimer.Start();
            await RunSafeAsync(() => _shell.LoadAsync());
        };
        Closed += (_, _) => _pollTimer.Stop();
    }

    private Grid BuildContent()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };

        var tabs = new Tabs { Margin = new Thickness(8, 8, 8, 0) };
        tabs.Items.Add(new ArcTabItem { Header = "实时抓包", Content = CapturePage.Build(_shell.Capture, this) });
        tabs.Items.Add(new ArcTabItem { Header = "会话与包", Content = LibraryPage.Build(_shell.Library, this) });
        tabs.Items.Add(new ArcTabItem { Header = "工具箱", Content = ToolboxPage.Build(_shell, this) });
        tabs.Bind(SelectingItemsControl.SelectedIndexProperty, new Binding(nameof(ShellViewModel.SelectedTabIndex)) { Mode = BindingMode.TwoWay });
        Grid.SetRow(tabs, 0);
        root.Children.Add(tabs);

        var status = new TextBlock
        {
            Margin = new Thickness(12, 6, 12, 8),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(ShellViewModel.StatusText)));
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        return root;
    }

    /// <summary>窗口级异常兜底：写回当前页签的状态栏，不弹未处理异常。</summary>
    internal async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            switch (_shell.SelectedTabIndex)
            {
                case 0:
                    _shell.Capture.ReportUnexpected(ex);
                    break;
                case 2:
                    _shell.Toolbox.ReportUnexpected(ex);
                    break;
                default:
                    _shell.Library.ReportUnexpected(ex);
                    break;
            }
        }
    }

    /// <summary>复制文本到剪贴板（工具箱输出用）。</summary>
    internal async Task CopyAsync(string text) =>
        await (GetTopLevel(this)?.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask).ConfigureAwait(true);

    private async Task RunPollAsync()
    {
        if (_shell.Capture.IsCapturing)
        {
            await RunSafeAsync(() => _shell.Capture.PollAsync());
        }
    }
}
