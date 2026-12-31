namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>
/// 包行右键菜单的命令裁剪（§24.2）：页面没有的能力不呈现，避免点了没反应的死项。
/// </summary>
public sealed class PacketContextMenuTests
{
    [Fact]
    public void IsSupported_无任何页面能力时_只保留复制摘要()
    {
        var hooks = new PacketMenuHooks();

        Assert.True(PacketContextMenu.IsSupported("packet.copy.summary", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.open.detail", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.binary.open", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.copy.hex", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.copy.text", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.copy.carray", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.copy.base64", hooks));
        Assert.False(PacketContextMenu.IsSupported("session.follow", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.export.selected", hooks));
    }

    [Fact]
    public void IsSupported_页面提供字节读取时_四个复制格式都可用()
    {
        var hooks = new PacketMenuHooks { LoadBytes = _ => Task.FromResult<byte[]?>(null) };

        Assert.True(PacketContextMenu.IsSupported("packet.copy.hex", hooks));
        Assert.True(PacketContextMenu.IsSupported("packet.copy.text", hooks));
        Assert.True(PacketContextMenu.IsSupported("packet.copy.carray", hooks));
        Assert.True(PacketContextMenu.IsSupported("packet.copy.base64", hooks));
    }

    [Fact]
    public void IsSupported_书签与知识类命令_始终不呈现()
    {
        var hooks = new PacketMenuHooks
        {
            LoadBytes = _ => Task.FromResult<byte[]?>(null),
            OpenDetail = () => { },
            OpenBinary = () => { },
            Follow = () => { },
            Modify = () => { },
            AddNote = () => { },
            FilterProtocol = _ => { },
            Export = () => Task.CompletedTask,
        };

        Assert.False(PacketContextMenu.IsSupported("packet.bookmark.toggle", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.knowledge.query", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.trait.explain", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.analyze.ai", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.copy.curl", hooks));
        Assert.False(PacketContextMenu.IsSupported("packet.filter.app", hooks));
    }
}
