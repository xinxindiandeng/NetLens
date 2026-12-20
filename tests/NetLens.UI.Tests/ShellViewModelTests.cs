namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>外壳视图模型测试（一页一条通道导航、状态栏文本随页面切换）。</summary>
public sealed class ShellViewModelTests
{
    [Fact]
    public async Task Shell_Navigate_UpdatesPageChannelFlagAndStatusText()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-ui-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var shell = graph.Get<ShellViewModel>();
            var changed = new List<string?>();
            shell.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            Assert.Equal(ShellPage.Nic, shell.Page);
            Assert.True(shell.IsChannelPage);
            Assert.Equal(shell.Capture.StatusText, shell.StatusText);

            shell.Navigate(ShellPage.App);
            Assert.Equal(ShellPage.App, shell.Page);
            Assert.True(shell.IsChannelPage);
            Assert.Contains(nameof(ShellViewModel.Page), changed);
            Assert.Contains(nameof(ShellViewModel.IsChannelPage), changed);

            shell.Navigate(ShellPage.Web);
            Assert.True(shell.IsChannelPage);
            Assert.Equal(shell.Library.StatusText, shell.StatusText);

            shell.Navigate(ShellPage.Diag);
            Assert.False(shell.IsChannelPage);
            Assert.Equal(shell.Library.StatusText, shell.StatusText);

            shell.Navigate(ShellPage.WeChat);
            Assert.False(shell.IsChannelPage);
            Assert.Contains("微信", shell.StatusText, StringComparison.Ordinal);

            shell.Navigate(ShellPage.Sessions);
            Assert.Equal(shell.Library.StatusText, shell.StatusText);

            shell.Navigate(ShellPage.Toolbox);
            Assert.Equal(shell.Toolbox.StatusText, shell.StatusText);

            shell.Navigate(ShellPage.Config);
            Assert.Contains("配置中心", shell.StatusText, StringComparison.Ordinal);

            // 子视图模型状态变化时，外壳状态栏文本随之通知
            changed.Clear();
            await shell.Library.RefreshAsync(ct);
            Assert.Contains(nameof(ShellViewModel.StatusText), changed);

            shell.SelectedTabIndex = 1;
            Assert.Equal(1, shell.SelectedTabIndex);
        }
        finally
        {
            try
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, recursive: true);
                }
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论（SQLite 连接可能延迟释放）。
            }
        }
    }
}
