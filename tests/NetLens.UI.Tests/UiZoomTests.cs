namespace NetLens.UI.Tests;

using NetLens.Kernel.Workspaces;
using NetLens.UI;
using Xunit;

/// <summary>界面缩放档位与坞宽自适应（纯函数）测试。</summary>
public sealed class UiZoomTests
{
    [Theory]
    [InlineData(0.8, 0.8)]
    [InlineData(0.84, 0.8)]
    [InlineData(1.19, 1.25)]
    [InlineData(9, 1.5)]
    public void Normalize_SnapsToNearestLevel(double input, double expected) =>
        Assert.Equal(expected, UiZoom.Normalize(input));

    [Fact]
    public void Next_And_Prev_StopAtBothEnds()
    {
        Assert.Equal(1.1, UiZoom.Next(1.0));
        Assert.Equal(1.5, UiZoom.Next(1.5));
        Assert.Equal(0.9, UiZoom.Prev(1.0));
        Assert.Equal(0.8, UiZoom.Prev(0.8));
    }

    [Fact]
    public void ResponsiveDockWidth_GrowsWithWindow_UnlessDragged()
    {
        // 窄窗：按比例增长低于默认值，保持默认 274
        Assert.Equal(274, WorkspaceLayoutDefaults.ResponsiveDockWidth(WorkspaceLayoutDefaults.DefaultDockWidth, 1200));
        // 宽窗：增长到 22% 后封顶 420
        Assert.Equal(420, WorkspaceLayoutDefaults.ResponsiveDockWidth(WorkspaceLayoutDefaults.DefaultDockWidth, 1920));
        // 用户拖拽过：原样返回，不再随窗口变化
        Assert.Equal(333, WorkspaceLayoutDefaults.ResponsiveDockWidth(333, 1920));
    }

    [Theory]
    [InlineData("12|345|1", 12, 345, true)]
    [InlineData(" 7|8|0 \n", 7, 8, false)]
    [InlineData("0|345|1", 0, 0, false)]
    [InlineData("12|345", 0, 0, false)]
    [InlineData("12|345|2", 0, 0, false)]
    [InlineData("a|b|c", 0, 0, false)]
    public void UiDetailMemory_Parse_AcceptsOnlyWellFormedRecords(string text, long sessionId, long packetId, bool open)
    {
        var parsed = UiDetailMemory.Parse(text);
        if (sessionId == 0)
        {
            Assert.Null(parsed);
        }
        else
        {
            Assert.Equal(new UiDetailMemory.Snapshot(sessionId, packetId, open), parsed);
        }
    }
}
