namespace NetLens.UI.Tests;

using System.Text;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Menus;
using NetLens.UI;
using Xunit;

/// <summary>
/// 原型 1:1 对齐的纯函数测试：右键菜单分组排序（<see cref="ContextMenuView.BuildRows"/>）、
/// 页面能力降级（<see cref="PacketContextMenu.WithPageCapability"/>）、curl 构建与三模式查找。
/// </summary>
public sealed class PrototypeParityTests
{
    private static ContextMenuItem Item(
        string id,
        ContextMenuSection section,
        int order = 0,
        string owner = ContextMenuOptions.CoreOwner,
        string? label = null,
        ContextMenuItemState state = ContextMenuItemState.Enabled,
        string? reason = null) =>
        new(id, label ?? id, section, order, Owner: owner, State: state, DisabledReason: reason);

    [Fact]
    public void BuildRows_包行_按原型22项顺序分组并追加插件分组()
    {
        var items = new List<ContextMenuItem>
        {
            Item("packet.export.selected", ContextMenuSection.Export, 0),
            Item("packet.filter.proto", ContextMenuSection.Filter, 1),
            Item("acme.tls.export-pem", ContextMenuSection.Plugin, 1, "acme.tls-tools"),
            Item("packet.open.detail", ContextMenuSection.Primary, 0),
            Item("packet.copy.summary", ContextMenuSection.Copy, 0),
            Item("packet.note.add", ContextMenuSection.Modify, 0),
            Item("packet.bookmark.toggle", ContextMenuSection.Primary, 2),
            Item("packet.binary.open", ContextMenuSection.Primary, 1),
            Item("packet.copy.curl", ContextMenuSection.Copy, 5),
            Item("acme.tls.chain", ContextMenuSection.Plugin, 0, "acme.tls-tools"),
            Item("packet.copy.hex", ContextMenuSection.Copy, 1),
            Item("packet.filter.app", ContextMenuSection.Filter, 0),
            Item("packet.modify.draft", ContextMenuSection.Modify, 4),
            Item("packet.copy.base64", ContextMenuSection.Copy, 4),
            Item("session.follow", ContextMenuSection.Filter, 2),
            Item("packet.analyze.ai", ContextMenuSection.Modify, 3),
            Item("packet.copy.text", ContextMenuSection.Copy, 2),
            Item("packet.knowledge.query", ContextMenuSection.Modify, 1),
            Item("packet.copy.carray", ContextMenuSection.Copy, 3),
            Item("packet.trait.explain", ContextMenuSection.Modify, 2),
        };

        var rows = ContextMenuView.BuildRows(items);

        string[] expected =
        [
            "packet.open.detail", "packet.binary.open", "packet.bookmark.toggle",
            "packet.copy.summary", "packet.copy.hex", "packet.copy.text", "packet.copy.carray", "packet.copy.base64", "packet.copy.curl",
            "packet.note.add", "packet.knowledge.query", "packet.trait.explain", "packet.analyze.ai", "packet.modify.draft",
            "packet.filter.app", "packet.filter.proto", "session.follow",
            "packet.export.selected",
            "acme.tls.chain", "acme.tls.export-pem",
        ];
        var actual = rows.Where(row => row.Kind == ContextMenuRowKind.Item).Select(row => row.Item!.CommandId).ToArray();
        Assert.Equal(expected, actual);

        // 5 个核心分组 + 1 个插件分组 → 5 条分隔线，插件标题 1 条并紧邻第一个插件项
        Assert.Equal(5, rows.Count(row => row.Kind == ContextMenuRowKind.Separator));
        var headerIndex = rows.ToList().FindIndex(row => row.Kind == ContextMenuRowKind.GroupHeader);
        Assert.True(headerIndex > 0);
        Assert.Equal("插件 · acme.tls-tools（Plugin 分区）", rows[headerIndex].Text);
        Assert.Equal("acme.tls.chain", rows[headerIndex + 1].Item!.CommandId);
        Assert.Equal(ContextMenuRowKind.Separator, rows[headerIndex - 1].Kind);
    }

    [Fact]
    public void BuildRows_载荷选区_按原型10项顺序分组()
    {
        var items = new List<ContextMenuItem>
        {
            Item("payload.find.next", ContextMenuSection.Copy, 9),
            Item("payload.note.add", ContextMenuSection.Modify, 1),
            Item("payload.binary.open", ContextMenuSection.Primary, 0),
            Item("payload.copy.base64", ContextMenuSection.Copy, 4),
            Item("payload.field.explain", ContextMenuSection.Modify, 0),
            Item("payload.copy.hex", ContextMenuSection.Copy, 0),
            Item("payload.modify.draft", ContextMenuSection.Modify, 2),
            Item("payload.copy.text", ContextMenuSection.Copy, 2),
            Item("payload.copy.hex.offsets", ContextMenuSection.Copy, 1),
            Item("payload.copy.carray", ContextMenuSection.Copy, 3),
        };

        var rows = ContextMenuView.BuildRows(items);

        string[] expected =
        [
            "payload.binary.open",
            "payload.copy.hex", "payload.copy.hex.offsets", "payload.copy.text", "payload.copy.carray", "payload.copy.base64",
            "payload.field.explain", "payload.note.add", "payload.modify.draft", "payload.find.next",
        ];
        Assert.Equal(expected, rows.Where(r => r.Kind == ContextMenuRowKind.Item).Select(r => r.Item!.CommandId).ToArray());
        Assert.Equal(2, rows.Count(r => r.Kind == ContextMenuRowKind.Separator));
        Assert.DoesNotContain(rows, r => r.Kind == ContextMenuRowKind.GroupHeader);
    }

    [Fact]
    public void BuildRows_非原型目标_按分区与Order排序()
    {
        var items = new List<ContextMenuItem>
        {
            Item("app.analyze.ai", ContextMenuSection.Modify, 2),
            Item("app.copy", ContextMenuSection.Copy, 0),
            Item("app.filter", ContextMenuSection.Filter, 1),
            Item("app.open", ContextMenuSection.Primary, 0),
            Item("app.filter2", ContextMenuSection.Filter, 0),
        };

        var rows = ContextMenuView.BuildRows(items);

        Assert.Equal(
            ["app.open", "app.analyze.ai", "app.filter2", "app.filter", "app.copy"],
            rows.Where(r => r.Kind == ContextMenuRowKind.Item).Select(r => r.Item!.CommandId).ToArray());
        Assert.Equal(3, rows.Count(r => r.Kind == ContextMenuRowKind.Separator));
    }

    [Fact]
    public void BuildRows_空列表返回空行()
    {
        Assert.Empty(ContextMenuView.BuildRows([]));
    }

    [Fact]
    public void WithPageCapability_页面无能力时降级为禁用并写明原因()
    {
        var hooks = new PacketMenuHooks { LoadBytes = _ => Task.FromResult<byte[]?>(null) };
        var curl = Item("packet.copy.curl", ContextMenuSection.Copy, 5);
        var degraded = PacketContextMenu.WithPageCapability(curl, hooks);
        Assert.Equal(ContextMenuItemState.Disabled, degraded.State);
        Assert.Equal(PacketContextMenu.PageUnavailableReason("packet.copy.curl"), degraded.DisabledReason);

        var bookmark = Item("packet.bookmark.toggle", ContextMenuSection.Primary, 2);
        var noBookmark = PacketContextMenu.WithPageCapability(bookmark, hooks);
        Assert.Equal(ContextMenuItemState.Disabled, noBookmark.State);
        Assert.Equal("书签功能尚未接入", noBookmark.DisabledReason);

        // 已有禁用原因（来自模型，例如只读会话 / 知识模块未加载）不被页面原因覆盖
        var alreadyDisabled = Item("packet.knowledge.query", ContextMenuSection.Modify, 1, state: ContextMenuItemState.Disabled, reason: "知识模块未加载，请先启用知识助手。");
        var kept = PacketContextMenu.WithPageCapability(alreadyDisabled, hooks);
        Assert.Equal("知识模块未加载，请先启用知识助手。", kept.DisabledReason);

        // 有对应能力时保持可用
        var supported = new PacketMenuHooks
        {
            LoadBytes = _ => Task.FromResult<byte[]?>(null),
            LoadCurl = _ => Task.FromResult<string?>(null),
            ToggleBookmark = () => Task.FromResult<bool?>(true),
            FilterApp = _ => { },
            OpenDetail = () => { },
            OpenBinary = () => { },
            AddNote = () => { },
            Follow = () => { },
            Modify = () => { },
            FilterProtocol = _ => { },
            Export = () => Task.CompletedTask,
        };
        foreach (var id in new[]
        {
            "packet.open.detail", "packet.binary.open", "packet.bookmark.toggle", "packet.copy.summary", "packet.copy.hex",
            "packet.copy.text", "packet.copy.carray", "packet.copy.base64", "packet.copy.curl", "packet.note.add",
            "packet.modify.draft", "packet.filter.app", "packet.filter.proto", "session.follow", "packet.export.selected",
            "acme.tls.chain", "acme.tls.export-pem",
        })
        {
            Assert.True(PacketContextMenu.IsSupported(id, supported), id);
        }
    }

    [Fact]
    public void PageUnavailableReason_覆盖所有页面能力缺口()
    {
        Assert.Equal("知识模块未加载，请先启用知识助手。", PacketContextMenu.PageUnavailableReason("packet.knowledge.query"));
        Assert.Equal("知识模块未加载，请先启用知识助手。", PacketContextMenu.PageUnavailableReason("packet.trait.explain"));
        Assert.Equal("需启用 AI 模块或开启离线分析。", PacketContextMenu.PageUnavailableReason("packet.analyze.ai"));
        Assert.Equal("过滤表达式不支持应用维度", PacketContextMenu.PageUnavailableReason("packet.filter.app"));
        Assert.Equal("当前页面不支持按协议筛选", PacketContextMenu.PageUnavailableReason("packet.filter.proto"));
        Assert.Equal("当前页面不可用", PacketContextMenu.PageUnavailableReason("unknown.command"));
    }

    [Fact]
    public void HttpCurlBuilder_生成带请求头与URL的curl命令()
    {
        var raw = Encoding.ASCII.GetBytes(
            "GET /api/items?q=1 HTTP/1.1\r\nHost: example.com\r\nAccept: */*\r\nUser-Agent: NetLens\r\n\r\n");

        var curl = HttpCurlBuilder.TryBuild(raw);

        Assert.Equal("curl -X GET 'http://example.com/api/items?q=1' -H 'Accept: */*' -H 'User-Agent: NetLens'", curl);
    }

    [Fact]
    public void HttpCurlBuilder_POST带正文_省略Host与ContentLength并转义单引号()
    {
        var raw = Encoding.ASCII.GetBytes(
            "POST /submit HTTP/1.1\r\nHost: api.test\r\nContent-Type: application/json\r\nContent-Length: 17\r\n\r\n{\"name\":\"a'b\"}");

        var curl = HttpCurlBuilder.TryBuild(raw);

        Assert.Equal(
            "curl -X POST 'http://api.test/submit' -H 'Content-Type: application/json' --data-raw '{\"name\":\"a'\\''b\"}'",
            curl);
    }

    [Fact]
    public void HttpCurlBuilder_跳过前导帧头并识别请求行()
    {
        var prefix = new byte[] { 0x00, 0x01, 0x02, 0x03, 0xff };
        var request = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: h\r\n\r\n");
        var raw = prefix.Concat(request).ToArray();

        Assert.Equal("curl -X GET 'http://h/'", HttpCurlBuilder.TryBuild(raw));
    }

    [Fact]
    public void HttpCurlBuilder_非HTTP请求或空输入返回null()
    {
        Assert.Null(HttpCurlBuilder.TryBuild([]));
        Assert.Null(HttpCurlBuilder.TryBuild(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n")));
        Assert.Null(HttpCurlBuilder.TryBuild(Encoding.ASCII.GetBytes("hello world")));
    }

    [Fact]
    public void Build_紧凑排列_字节相邻且分组处留空格_表头同步()
    {
        var bytes = new byte[16];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)i;
        }

        var compact = HexDumpFormatter.Build(bytes, 16, ByteTextEncoding.Utf8, upperCase: true, offsetBase: 16, spaced: false);
        var lines = compact.Text.Split('\n');
        Assert.Contains("Hex（每字节 2 位·紧凑 · 8B 分组） 大写", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("0001020304050607 08090A0B0C0D0E0F", lines[1].TrimStart(), StringComparison.Ordinal);
        Assert.Contains("0001020304050607 08090A0B0C0D0E0F", lines[2], StringComparison.Ordinal);
        Assert.Contains("|", lines[2], StringComparison.Ordinal);

        // 紧凑排列下字节映射仍正确：第 9 字节（偏移 8）位于分组空格之后
        Assert.True(HexDumpFormatter.TrySelectRange(compact, 8, 2, out var start, out var end));
        Assert.Equal("0809", compact.Text.Substring(start, end - start));
        Assert.True(HexDumpFormatter.TryMapSelection(compact, start, end, out var offset, out var length));
        Assert.Equal(8, offset);
        Assert.Equal(2, length);

        var spaced = HexDumpFormatter.Build(bytes, 16, ByteTextEncoding.Utf8, upperCase: false, offsetBase: 16, spaced: true);
        Assert.Contains("00 01 02 03 04 05 06 07", spaced.Text.Split('\n')[2], StringComparison.Ordinal);
        Assert.Contains(" 08 09", spaced.Text.Split('\n')[2], StringComparison.Ordinal);
    }

    [Fact]
    public void Find_Hex模式校验偶数位并命中()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f 47 45 54");

        var hit = HexDumpFormatter.Find(dump, "0x47 45", HexFindMode.Hex, out var error);
        Assert.Null(error);
        Assert.Equal(2, hit.Offsets.Count);
        Assert.Equal(0, hit.Offsets[0]);
        Assert.Equal(5, hit.Offsets[1]);
        Assert.Equal(2, hit.Length);

        var odd = HexDumpFormatter.Find(dump, "4", HexFindMode.Hex, out var oddError);
        Assert.Empty(odd.Offsets);
        Assert.Equal("Hex 查询需为偶数位十六进制（如 45 00 7f）", oddError);

        var bad = HexDumpFormatter.Find(dump, "zz", HexFindMode.Hex, out var badError);
        Assert.Empty(bad.Offsets);
        Assert.NotNull(badError);
    }

    [Fact]
    public void Find_文本模式按UTF8查找_自动模式沿用旧行为()
    {
        var dump = HexDumpFormatter.Build("47 45 54 20 2f");

        var text = HexDumpFormatter.Find(dump, "GET", HexFindMode.Text, out var error);
        Assert.Null(error);
        Assert.Single(text.Offsets);
        Assert.Equal(0, text.Offsets[0]);
        Assert.Equal(3, text.Length);

        var auto = HexDumpFormatter.Find(dump, "47 45", HexFindMode.Auto, out var autoError);
        Assert.Null(autoError);
        Assert.Single(auto.Offsets);
        Assert.Equal(0, auto.Offsets[0]);
        Assert.Equal(2, auto.Length);

        var empty = HexDumpFormatter.Find(dump, "  ", HexFindMode.Hex, out var emptyError);
        Assert.Empty(empty.Offsets);
        Assert.Null(emptyError);
    }
}
