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

    [Fact]
    public void IsSupported_书签与TLS命令在页面具备能力时可用()
    {
        var hooks = new PacketMenuHooks
        {
            LoadBytes = _ => Task.FromResult<byte[]?>(null),
            ToggleBookmark = () => Task.FromResult<bool?>(true),
            FilterApp = _ => { },
        };

        Assert.True(PacketContextMenu.IsSupported("packet.bookmark.toggle", hooks));
        Assert.True(PacketContextMenu.IsSupported("packet.filter.app", hooks));
        Assert.True(PacketContextMenu.IsSupported("acme.tls.chain", hooks));
        Assert.True(PacketContextMenu.IsSupported("acme.tls.export-pem", hooks));

        var withoutBytes = new PacketMenuHooks { ToggleBookmark = () => Task.FromResult<bool?>(true) };
        Assert.False(PacketContextMenu.IsSupported("acme.tls.chain", withoutBytes));
        Assert.False(PacketContextMenu.IsSupported("acme.tls.export-pem", withoutBytes));
    }

    [Fact]
    public void FilterExpressionBuilder_AppAndProtocol_EscapesAndMapsKeywords()
    {
        Assert.Equal("app.name == \"chrome.exe\"", FilterExpressionBuilder.ByApp("chrome.exe"));
        Assert.Equal("app.name == \"a\\\"b\\\\c\"", FilterExpressionBuilder.ByApp("a\"b\\c"));

        Assert.Equal("http", FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.Http1));
        Assert.Equal("http2", FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.Http2));
        Assert.Equal("http3", FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.Http3));
        Assert.Equal("tls", FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.Tls));
        Assert.Equal("websocket", FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.WebSocket));
        Assert.Null(FilterExpressionBuilder.ProtocolKeyword(NetLens.Kernel.Models.ProtocolId.Unknown));

        // Invalid app names are rejected instead of producing broken expressions
        Assert.Throws<ArgumentException>(() => FilterExpressionBuilder.ByApp("   "));
    }

}
