namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>
/// 应用通道列表裁剪测试：左侧「应用列表」只承载进程窗口选中的程序，
/// 选择器（pid / 名称 / 路径）与 AppId（路径身份 / 名称身份）都必须能命中运行实例，未选中的实例一律不展示。
/// </summary>
public sealed class ChannelPickerSelectionTests
{
    private static readonly RunningAppDto Chrome = new(100, "chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe");
    private static readonly RunningAppDto Notepad = new(200, "notepad.exe", @"C:\Windows\System32\notepad.exe");

    [Fact]
    public void MatchesSelection_PidNameAndPathSelectors_OnlyMatchSelectedInstances()
    {
        // 1) pid 选择器只命中对应实例。
        var byPid = new AppCaptureSelection(Selectors: ["pid:100"]);
        Assert.True(ChannelPickerViewModel.MatchesSelection(Chrome, byPid));
        Assert.False(ChannelPickerViewModel.MatchesSelection(Notepad, byPid));

        // 2) 名称选择器（忽略大小写与 .exe 后缀）按应用身份命中。
        var byName = new AppCaptureSelection(Selectors: ["Chrome"]);
        Assert.True(ChannelPickerViewModel.MatchesSelection(Chrome, byName));
        Assert.False(ChannelPickerViewModel.MatchesSelection(Notepad, byName));

        // 3) 路径选择器与进程路径规范化后一致才命中。
        var byPath = new AppCaptureSelection(Selectors: [@"c:\program files\google\chrome\application\chrome.exe"]);
        Assert.True(ChannelPickerViewModel.MatchesSelection(Chrome, byPath));
        Assert.False(ChannelPickerViewModel.MatchesSelection(Notepad, byPath));
    }

    [Fact]
    public void MatchesSelection_AppIds_MatchPathAndNameIdentity()
    {
        // 路径身份（进程带路径时派生）与名称身份（无路径时派生）都能命中同一实例。
        var byPathId = new AppCaptureSelection(AppIds: [AppIdentityFactory.Create(Chrome.Name, Chrome.Path)]);
        var byNameId = new AppCaptureSelection(AppIds: [AppIdentityFactory.CreateForName(Chrome.Name)]);
        Assert.True(ChannelPickerViewModel.MatchesSelection(Chrome, byPathId));
        Assert.True(ChannelPickerViewModel.MatchesSelection(Chrome, byNameId));
        Assert.False(ChannelPickerViewModel.MatchesSelection(Notepad, byPathId));
        Assert.False(ChannelPickerViewModel.MatchesSelection(Notepad, byNameId));

        // 空选择（没有选择器也没有 AppId）不命中任何实例：列表不会退回「全部运行进程」。
        Assert.False(ChannelPickerViewModel.MatchesSelection(Chrome, new AppCaptureSelection()));
    }
}
