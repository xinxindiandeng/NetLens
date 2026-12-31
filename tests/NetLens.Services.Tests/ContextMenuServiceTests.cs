namespace NetLens.Services.Tests;

using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Menus;
using NetLens.Kernel.Primitives;
using NetLens.Services.ContextMenu;
using Xunit;

/// <summary>上下文菜单服务（§24.1 / §3.9）：命令目录、四个核心 provider、去重排序裁剪、插件降级与预算。</summary>
public sealed class ContextMenuServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ShowContextMenuUseCase_BuildsModel_AndRejectsNullTarget()
    {
        var log = new CollectingLogSink();
        var useCase = new ShowContextMenuUseCase(
            new ContextMenuService([new PacketContextMenuProvider()]),
            new UseCaseRunner(log, new FakeClock(new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero))));

        var result = await useCase.ExecuteAsync(
            new ShowContextMenuCommand(new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1)),
            Ct);
        Assert.True(result.IsSuccess);
        Assert.NotEmpty(result.Value!.Items);
        Assert.True(log.HasEvent(LogEvents.UseCaseCompleted));

        var invalid = await useCase.ExecuteAsync(new ShowContextMenuCommand(null!), Ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("app.context_menu.target_required", invalid.Error!.Code);
    }

    [Fact]
    public async Task Catalog_ContainsCoreCommands_AndServiceLookupsIgnoreCase()
    {
        var all = ContextMenuCommandCatalog.All;
        Assert.Equal(31, all.Count);
        Assert.True(ContextMenuCommandCatalog.TryGet("packet.open.detail", out var open));
        Assert.Equal("查看详情", open.DefaultLabel);
        Assert.Equal(ContextMenuSection.Primary, open.Section);
        Assert.Equal("Enter", open.DefaultShortcut);
        Assert.True(ContextMenuCommandCatalog.TryGet(" PACKET.COPY.CURL ", out var curl));
        Assert.Equal(ContextMenuSection.Copy, curl.Section);
        Assert.Contains("http", curl.Requirements ?? []);
        Assert.False(ContextMenuCommandCatalog.TryGet("nope", out _));
        Assert.False(ContextMenuCommandCatalog.TryGet("  ", out _));
        Assert.False(ContextMenuCommandCatalog.TryGet(null, out _));

        var service = new ContextMenuService([]);
        Assert.Equal(31, service.ListCommands().Count);
        Assert.True(service.TryGetCommand("packet.copy.hex", out var hex));
        Assert.Equal("Ctrl+Shift+H", hex.DefaultShortcut);
        Assert.False(service.TryGetCommand("bad.command", out _));
        Assert.False(service.TryGetCommand(null, out _));
        Assert.Equal(5, service.Options.CoreBudgetMs);
        Assert.Equal(24, service.Options.MaxCoreItems);
        Assert.Equal(6, service.Options.MaxPluginItems);
    }

    [Fact]
    public async Task PacketProvider_EnablesByModulesAndAttributes()
    {
        var provider = new PacketContextMenuProvider();
        Assert.Equal("core.packet", provider.Id);
        Assert.Equal(10, provider.Priority);

        var rich = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 5,
            Attributes: Attrs(("hasCurl", "true"), ("hasFlow", "true"), ("bookmarked", "true"), ("app", "chrome"), ("protocol", "http")));
        var items = await provider.ContributeAsync(Ctx(rich, modules: ["knowledge", "ai", "rules"]), Ct);

        Assert.Equal(18, items.Count);
        Assert.All(items, item => Assert.Equal(ContextMenuOptions.CoreOwner, item.Owner));
        var bookmark = items.Single(item => item.CommandId == "packet.bookmark.toggle");
        Assert.Equal("移除书签", bookmark.Label);
        Assert.Equal(ContextMenuItemState.Checked, bookmark.State);
        Assert.All(
            items.Where(item => item.CommandId != "packet.bookmark.toggle"),
            item => Assert.Equal(ContextMenuItemState.Enabled, item.State));

        var bare = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 5,
            Attributes: Attrs(("hasPayload", "false"), ("writable", "false"), ("persisted", "false")));
        var disabled = await provider.ContributeAsync(Ctx(bare), Ct);

        Assert.Equal(18, disabled.Count);
        Assert.Equal("添加书签", disabled.Single(item => item.CommandId == "packet.bookmark.toggle").Label);
        AssertState(disabled, "packet.open.detail", ContextMenuItemState.Enabled);
        AssertState(disabled, "packet.copy.summary", ContextMenuItemState.Enabled);
        AssertState(disabled, "packet.binary.open", ContextMenuItemState.Disabled, "仅元数据可用（原始字节不可读）。");
        AssertState(disabled, "packet.bookmark.toggle", ContextMenuItemState.Disabled, "当前会话只读，无法修改书签。");
        AssertState(disabled, "packet.knowledge.query", ContextMenuItemState.Disabled, "知识模块未加载，请先启用知识助手。");
        AssertState(disabled, "packet.trait.explain", ContextMenuItemState.Disabled, "知识模块未加载，请先启用知识助手。");
        AssertState(disabled, "packet.analyze.ai", ContextMenuItemState.Disabled, "需启用 AI 模块或开启离线分析。");
        AssertState(disabled, "packet.note.add", ContextMenuItemState.Disabled, "当前会话只读，无法写入备注。");
        AssertState(disabled, "packet.modify.draft", ContextMenuItemState.Disabled, "改包通道不可用（规则模块未加载）。");
        AssertState(disabled, "packet.filter.app", ContextMenuItemState.Disabled, "该包没有应用归属。");
        AssertState(disabled, "packet.filter.proto", ContextMenuItemState.Disabled, "协议尚未识别。");
        AssertState(disabled, "session.follow", ContextMenuItemState.Disabled, "该包不属于可定位的流。");
        AssertState(disabled, "packet.copy.hex", ContextMenuItemState.Disabled, "原始字节不可读。");
        AssertState(disabled, "packet.copy.text", ContextMenuItemState.Disabled, "原始字节不可读。");
        AssertState(disabled, "packet.copy.carray", ContextMenuItemState.Disabled, "原始字节不可读。");
        AssertState(disabled, "packet.copy.base64", ContextMenuItemState.Disabled, "原始字节不可读。");
        AssertState(disabled, "packet.copy.curl", ContextMenuItemState.Disabled, "仅解码成功的 HTTP 请求可用");
        AssertState(disabled, "packet.export.selected", ContextMenuItemState.Disabled, "会话尚未持久化，无法导出。");

        var offline = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 5,
            Attributes: Attrs(("offlineAnalysis", "true")));
        var offlineItems = await provider.ContributeAsync(Ctx(offline), Ct);
        AssertState(offlineItems, "packet.analyze.ai", ContextMenuItemState.Enabled);

        var wrongKind = await provider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.ExchangeRow, ExchangeId: 1)), Ct);
        Assert.Empty(wrongKind);
    }

    [Fact]
    public async Task PayloadSelectionProvider_ReflectsSelectionAndModules()
    {
        var provider = new PayloadSelectionContextMenuProvider();
        Assert.Equal("core.payload-selection", provider.Id);
        Assert.Equal(20, provider.Priority);

        var target = new ContextMenuTarget(
            ContextMenuTargetKind.PacketPayloadSelection,
            PacketId: 5,
            Selection: new ByteSelection(2, 4));
        var items = await provider.ContributeAsync(Ctx(target), Ct);

        Assert.Equal(11, items.Count);
        AssertState(items, "payload.binary.open", ContextMenuItemState.Enabled);
        AssertState(items, "payload.field.explain", ContextMenuItemState.Disabled, "知识模块未加载，请先启用知识助手。");
        AssertState(items, "payload.find.next", ContextMenuItemState.Enabled);
        AssertState(items, "viewer.find.open", ContextMenuItemState.Enabled);
        AssertState(items, "payload.note.add", ContextMenuItemState.Enabled);
        AssertState(items, "payload.modify.draft", ContextMenuItemState.Disabled, "改包通道不可用（规则模块未加载）。");
        AssertState(items, "payload.copy.hex", ContextMenuItemState.Enabled);
        AssertState(items, "payload.copy.hex.offsets", ContextMenuItemState.Enabled);
        AssertState(items, "payload.copy.text", ContextMenuItemState.Enabled);
        AssertState(items, "payload.copy.carray", ContextMenuItemState.Enabled);
        AssertState(items, "payload.copy.base64", ContextMenuItemState.Enabled);

        var withModules = await provider.ContributeAsync(Ctx(target, modules: ["knowledge", "rules"]), Ct);
        AssertState(withModules, "payload.field.explain", ContextMenuItemState.Enabled);
        AssertState(withModules, "payload.modify.draft", ContextMenuItemState.Enabled);

        var tooLong = await provider.ContributeAsync(
            Ctx(new ContextMenuTarget(ContextMenuTargetKind.PacketPayloadSelection, PacketId: 5, Selection: new ByteSelection(0, 100))),
            Ct);
        AssertState(tooLong, "payload.find.next", ContextMenuItemState.Disabled, "选区长度需在 1–64 字节之间才能查找。");

        var locked = await provider.ContributeAsync(
            Ctx(
                new ContextMenuTarget(
                    ContextMenuTargetKind.PacketPayloadSelection,
                    PacketId: 5,
                    Selection: new ByteSelection(0, 2),
                    Attributes: Attrs(("viewerOpen", "false"), ("writable", "false"))),
                modules: ["knowledge", "rules"]),
            Ct);
        AssertState(locked, "viewer.find.open", ContextMenuItemState.Disabled, "字节查看器尚未打开。");
        AssertState(locked, "payload.note.add", ContextMenuItemState.Disabled, "当前会话只读，无法写入备注。");

        var emptySelection = await provider.ContributeAsync(
            Ctx(new ContextMenuTarget(ContextMenuTargetKind.PacketPayloadSelection, PacketId: 5, Selection: new ByteSelection(0, 0))),
            Ct);
        Assert.Empty(emptySelection);
        Assert.Empty(await provider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 5)), Ct));
    }

    [Fact]
    public async Task AppAndExchangeProviders_ReflectAttributes()
    {
        var appProvider = new AppContextMenuProvider();
        Assert.Equal("core.app", appProvider.Id);
        Assert.Equal(30, appProvider.Priority);

        var app = new ContextMenuTarget(ContextMenuTargetKind.AppChip, AppId: "chrome");
        var appItems = await appProvider.ContributeAsync(Ctx(app, modules: ["ai"], appName: "Chrome"), Ct);
        Assert.Equal(2, appItems.Count);
        var filterApp = appItems.Single(item => item.CommandId == "packet.filter.app");
        AssertState(appItems, "packet.filter.app", ContextMenuItemState.Enabled);
        Assert.Equal("按应用筛选：Chrome", filterApp.Label);
        AssertState(appItems, "packet.analyze.ai", ContextMenuItemState.Enabled);

        var noModule = await appProvider.ContributeAsync(Ctx(app, appName: "Chrome"), Ct);
        AssertState(noModule, "packet.analyze.ai", ContextMenuItemState.Disabled, "需启用 AI 模块或开启离线分析。");

        var offline = await appProvider.ContributeAsync(
            Ctx(new ContextMenuTarget(ContextMenuTargetKind.AppChip, AppId: "chrome", Attributes: Attrs(("offlineAnalysis", "true")))),
            Ct);
        AssertState(offline, "packet.analyze.ai", ContextMenuItemState.Enabled);

        var anonymous = await appProvider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.AppChip)), Ct);
        AssertState(anonymous, "packet.filter.app", ContextMenuItemState.Disabled, "该应用缺少标识，无法筛选。");
        Assert.Empty(await appProvider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1)), Ct));

        var exchangeProvider = new ExchangeContextMenuProvider();
        Assert.Equal("core.exchange", exchangeProvider.Id);
        Assert.Equal(40, exchangeProvider.Priority);
        var exchange = new ContextMenuTarget(
            ContextMenuTargetKind.ExchangeRow,
            ExchangeId: 9,
            Attributes: Attrs(("hasFlow", "true")));
        var exchangeItems = await exchangeProvider.ContributeAsync(Ctx(exchange), Ct);
        Assert.Equal(2, exchangeItems.Count);
        AssertState(exchangeItems, "session.follow", ContextMenuItemState.Enabled);
        AssertState(exchangeItems, "packet.export.selected", ContextMenuItemState.Enabled);

        var bare = new ContextMenuTarget(
            ContextMenuTargetKind.ExchangeRow,
            ExchangeId: 9,
            Attributes: Attrs(("persisted", "false")));
        var bareItems = await exchangeProvider.ContributeAsync(Ctx(bare), Ct);
        AssertState(bareItems, "session.follow", ContextMenuItemState.Disabled, "该事务不属于可定位的流。");
        AssertState(bareItems, "packet.export.selected", ContextMenuItemState.Disabled, "会话尚未持久化，无法导出。");
        Assert.Empty(await exchangeProvider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1)), Ct));
    }

    [Fact]
    public async Task BuildAsync_CorePacketRow_OrdersWithDynamicModulesAndAppChip()
    {
        var modules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var service = new ContextMenuService(
            [
                new PacketContextMenuProvider(),
                new PayloadSelectionContextMenuProvider(),
                new AppContextMenuProvider(),
                new ExchangeContextMenuProvider(),
            ],
            loadedModulesAccessor: () => modules);
        var target = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 5,
            Attributes: Attrs(("hasCurl", "true"), ("hasFlow", "true"), ("bookmarked", "true"), ("app", "chrome"), ("protocol", "http")));

        var model = await service.BuildAsync(target, ContextMenuTrigger.SecondaryClick, Ct);

        Assert.Equal(18, model.Items.Count);
        Assert.False(model.Degraded);
        Assert.Empty(model.EffectiveWarnings);
        Assert.Same(target, model.Target);
        Assert.Equal(ContextMenuTrigger.SecondaryClick, model.Trigger);
        for (var i = 1; i < model.Items.Count; i++)
        {
            Assert.True((int)model.Items[i].Section >= (int)model.Items[i - 1].Section);
        }

        Assert.Equal("packet.open.detail", model.Items[0].CommandId);
        Assert.Equal("packet.export.selected", model.Items[^1].CommandId);
        Assert.Equal(
            ["packet.copy.summary", "packet.copy.hex", "packet.copy.text", "packet.copy.carray", "packet.copy.base64", "packet.copy.curl"],
            model.Items.Where(item => item.Section == ContextMenuSection.Copy).Select(item => item.CommandId).ToArray());
        var bookmark = model.Items.Single(item => item.CommandId == "packet.bookmark.toggle");
        Assert.Equal("移除书签", bookmark.Label);
        Assert.Equal(ContextMenuItemState.Checked, bookmark.State);
        Assert.All(
            model.Items.Where(item => item.State == ContextMenuItemState.Disabled),
            item => Assert.False(string.IsNullOrWhiteSpace(item.DisabledReason)));

        modules.Add("knowledge");
        modules.Add("ai");
        modules.Add("rules");
        var enabled = await service.BuildAsync(target, ContextMenuTrigger.Keyboard, Ct);
        Assert.All(enabled.Items, item => Assert.NotEqual(ContextMenuItemState.Disabled, item.State));

        var appTarget = new ContextMenuTarget(
            ContextMenuTargetKind.AppChip,
            AppId: "chrome",
            Attributes: Attrs(("appName", "Chrome")));
        var appModel = await service.BuildAsync(appTarget, ContextMenuTrigger.LongPress, Ct);
        Assert.Equal(2, appModel.Items.Count);
        Assert.Equal("按应用筛选：Chrome", appModel.Items.Single(item => item.CommandId == "packet.filter.app").Label);
        Assert.Equal(ContextMenuItemState.Enabled, appModel.Items.Single(item => item.CommandId == "packet.analyze.ai").State);

        var exchangeTarget = new ContextMenuTarget(
            ContextMenuTargetKind.ExchangeRow,
            ExchangeId: 9,
            Attributes: Attrs(("hasFlow", "true")));
        var exchangeModel = await service.BuildAsync(exchangeTarget, ContextMenuTrigger.SecondaryClick, Ct);
        Assert.Equal(["session.follow", "packet.export.selected"], exchangeModel.Items.Select(item => item.CommandId).ToArray());
    }

    [Fact]
    public async Task BuildAsync_DedupesCoreCommandIds_AndKeepsFirstProvider()
    {
        var first = new TestProvider("core.first", 5, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Primary, label: "首个")]));
        var second = new TestProvider("core.second", 6, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Primary, label: "第二个")]));
        var service = new ContextMenuService([second, first]);

        var model = await service.BuildAsync(new ContextMenuTarget(ContextMenuTargetKind.SessionItem), ContextMenuTrigger.SecondaryClick, Ct);

        var item = Assert.Single(model.Items);
        Assert.Equal("首个", item.Label);
        Assert.False(model.Degraded);
        Assert.Empty(model.EffectiveWarnings);
    }

    [Fact]
    public async Task BuildAsync_InvalidTargets_ThrowValidation()
    {
        var service = new ContextMenuService([new PacketContextMenuProvider()]);

        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.PacketRow));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.ProtocolField, PacketId: 0));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.PacketPayloadSelection, PacketId: 5));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.PacketPayloadSelection, PacketId: 5, Selection: new ByteSelection(0, 0)));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.ExchangeRow));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.FlowItem));
        await AssertInvalidAsync(service, new ContextMenuTarget(ContextMenuTargetKind.AppChip, AppId: "  "));

        await Assert.ThrowsAsync<ArgumentNullException>(() => service.BuildAsync(null!, ContextMenuTrigger.Keyboard, Ct));

        foreach (var kind in new[] { ContextMenuTargetKind.SessionItem, ContextMenuTargetKind.RuleItem, ContextMenuTargetKind.PluginItem })
        {
            var model = await service.BuildAsync(new ContextMenuTarget(kind), ContextMenuTrigger.OverflowButton, Ct);
            Assert.Empty(model.Items);
            Assert.False(model.Degraded);
        }

        var flowModel = await service.BuildAsync(new ContextMenuTarget(ContextMenuTargetKind.FlowItem, FlowId: 3), ContextMenuTrigger.SecondaryClick, Ct);
        Assert.Empty(flowModel.Items);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.BuildAsync(new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1), ContextMenuTrigger.Keyboard, cts.Token));
    }

    [Fact]
    public async Task BuildAsync_CoreFailuresAndLimits_WarnWithoutDegrading()
    {
        var valid = new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1);

        var log = new CollectingLogSink();
        var broken = new TestProvider("core.bad", 5, (_, _) => throw new InvalidOperationException("boom"));
        var healthy = new TestProvider("core.ok", 6, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Primary)]));
        {
            var service = new ContextMenuService([broken, healthy], log: log);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Single(model.Items);
            Assert.False(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("核心菜单 provider core.bad 异常，已跳过：boom", warning, StringComparison.Ordinal);
        }

        var never = new TaskCompletionSource<IReadOnlyList<ContextMenuItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new TestProvider("core.slow", 5, (_, _) => new ValueTask<IReadOnlyList<ContextMenuItem>>(never.Task));
        var overBudgetLog = new CollectingLogSink();
        {
            var service = new ContextMenuService([slow], options: new ContextMenuOptions(CoreBudgetMs: 5), log: overBudgetLog);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Empty(model.Items);
            Assert.False(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("核心菜单 provider core.slow 超出预算 5 ms，已跳过。", warning, StringComparison.Ordinal);
            Assert.Contains(
                overBudgetLog.Entries,
                entry => entry.EventId == LogEvents.ContextMenuOverBudget && entry.Level == LogLevel.Debug);
        }

        var twoItems = new TestProvider("core.two", 5, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [
                Item("packet.open.detail", ContextMenuSection.Primary, order: 0),
                Item("packet.copy.summary", ContextMenuSection.Copy, order: 0),
            ]));
        {
            var service = new ContextMenuService([twoItems], options: new ContextMenuOptions(MaxCoreItems: 1));
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal("packet.open.detail", Assert.Single(model.Items).CommandId);
            Assert.False(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("核心菜单项超过上限 1", warning, StringComparison.Ordinal);
            Assert.Contains("已截断 1 项", warning, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task BuildAsync_NormalizesLabelsReasonsHiddenItemsAndChildren()
    {
        var valid = new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1);
        var childDisabled = Item("child.disabled", ContextMenuSection.Primary, label: "子项二", state: ContextMenuItemState.Disabled);
        var childHidden = Item("child.hidden", ContextMenuSection.Primary, label: "隐藏子项", state: ContextMenuItemState.Hidden);
        var childLong = Item("child.long", ContextMenuSection.Primary, label: "abcdefgh");
        var hidden = Item("hidden.item", ContextMenuSection.Primary, label: "隐藏", state: ContextMenuItemState.Hidden);
        var noReason = Item("no.reason", ContextMenuSection.Modify, label: "禁用项", state: ContextMenuItemState.Disabled);
        var blankLabel = Item("blank.label", ContextMenuSection.Copy, label: " ");
        var parentItem = Item(
            "parent.item",
            ContextMenuSection.Inspect,
            label: "abcdefgh",
            children: [childHidden, childDisabled, childLong]);
        var blankCommand = Item("  ", ContextMenuSection.Primary, label: "空命令");
        var provider = new TestProvider("core.mix", 5, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [hidden, blankCommand, noReason, blankLabel, parentItem]));

        {
            var service = new ContextMenuService([provider], options: new ContextMenuOptions(MaxLabelChars: 4));
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal(3, model.Items.Count);

            var trimmedParent = model.Items.Single(item => item.CommandId == "parent.item");
            Assert.Equal("abc…", trimmedParent.Label);
            Assert.NotNull(trimmedParent.Children);
            Assert.Equal(2, trimmedParent.Children!.Count);
            Assert.Equal("abc…", trimmedParent.Children.Single(child => child.CommandId == "child.long").Label);
            Assert.Equal("当前不可用（未说明原因）。", trimmedParent.Children!.Single(child => child.CommandId == "child.disabled").DisabledReason);
            Assert.DoesNotContain(trimmedParent.Children!, child => child.CommandId == "child.hidden");

            var disabled = model.Items.Single(item => item.CommandId == "no.reason");
            Assert.Equal(ContextMenuItemState.Disabled, disabled.State);
            Assert.Equal("当前不可用（未说明原因）。", disabled.DisabledReason);

            var blank = model.Items.Single(item => item.CommandId == "blank.label");
            Assert.Equal("bla…", blank.Label);
            Assert.DoesNotContain(model.Items, item => item.CommandId == "hidden.item" || item.CommandId.Trim().Length == 0);
        }

        {
            var noSubMenus = new ContextMenuService([provider], options: new ContextMenuOptions(MaxSubMenuDepth: 0));
            var model = await noSubMenus.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            var parent = model.Items.Single(item => item.CommandId == "parent.item");
            Assert.Null(parent.Children);
        }
    }

    [Fact]
    public async Task BuildAsync_PluginProviders_OrderNormalizeAndDegradeOnFailures()
    {
        var valid = new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1);
        var core = new TestProvider("core.base", 10, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Primary, label: "查看详情")]));
        var plugin = new TestProvider("plugin.a", 100, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [
                Item("plugin.run", ContextMenuSection.Plugin, order: 2, label: "运行", owner: ContextMenuOptions.CoreOwner),
                Item("plugin.other", ContextMenuSection.Plugin, order: 1, label: "其它", owner: " "),
                Item("plugin.hidden", ContextMenuSection.Plugin, order: 0, state: ContextMenuItemState.Hidden),
                Item("  ", ContextMenuSection.Plugin, order: 3),
            ]));

        {
            var service = new ContextMenuService([core, plugin]);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal(3, model.Items.Count);
            Assert.False(model.Degraded);
            Assert.Empty(model.EffectiveWarnings);
            Assert.Equal("packet.open.detail", model.Items[0].CommandId);
            Assert.Equal(["plugin.other", "plugin.run"], model.Items.Skip(1).Select(item => item.CommandId).ToArray());
            Assert.All(model.Items.Skip(1), item => Assert.Equal("plugin.a", item.Owner));
            Assert.All(model.Items.Skip(1), item => Assert.Equal(ContextMenuSection.Plugin, item.Section));
        }

        var wrongSection = new TestProvider("plugin.bad", 100, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("plugin.baditem", ContextMenuSection.Primary)]));
        var log = new CollectingLogSink();
        {
            var service = new ContextMenuService([core, wrongSection], log: log);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal("packet.open.detail", Assert.Single(model.Items).CommandId);
            Assert.True(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("plugin.bad", warning, StringComparison.Ordinal);
            Assert.Contains("未落在 Plugin 分组", warning, StringComparison.Ordinal);
            Assert.True(log.HasEvent(LogEvents.ContextMenuProviderFailed));
        }

        var conflict = new TestProvider("plugin.dup", 100, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Plugin, label: "插件覆盖")]));
        var conflictLog = new CollectingLogSink();
        {
            var service = new ContextMenuService([core, conflict], log: conflictLog);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            var item = Assert.Single(model.Items);
            Assert.Equal("查看详情", item.Label);
            Assert.True(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("与既有命令冲突，已丢弃。", warning, StringComparison.Ordinal);
            Assert.True(conflictLog.HasEvent(LogEvents.ContextMenuProviderFailed));
        }

        var pluginA = new TestProvider("plugin.a", 100, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("plugin.shared", ContextMenuSection.Plugin)]));
        var pluginB = new TestProvider("plugin.b", 200, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("plugin.shared", ContextMenuSection.Plugin)]));
        var sharedLog = new CollectingLogSink();
        {
            var service = new ContextMenuService([core, pluginB, pluginA], log: sharedLog);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal(2, model.Items.Count);
            Assert.Equal("plugin.a", model.Items[1].Owner);
            Assert.True(model.Degraded);
            Assert.Contains("与既有命令冲突", Assert.Single(model.EffectiveWarnings), StringComparison.Ordinal);
            Assert.True(sharedLog.HasEvent(LogEvents.ContextMenuProviderFailed));
        }

        var throwingLog = new CollectingLogSink();
        var throwing = new TestProvider("plugin.err", 100, (_, _) => throw new InvalidOperationException("plug boom"));
        {
            var service = new ContextMenuService([core, throwing], log: throwingLog);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal("packet.open.detail", Assert.Single(model.Items).CommandId);
            Assert.True(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("插件菜单 provider plugin.err 异常，已跳过：plug boom", warning, StringComparison.Ordinal);
            Assert.True(throwingLog.HasEvent(LogEvents.ContextMenuProviderFailed));
        }

        var never = new TaskCompletionSource<IReadOnlyList<ContextMenuItem>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new TestProvider("plugin.slow", 100, (_, _) => new ValueTask<IReadOnlyList<ContextMenuItem>>(never.Task));
        var timeoutLog = new CollectingLogSink();
        {
            var service = new ContextMenuService([core, slow], options: new ContextMenuOptions(PluginBudgetMs: 5), log: timeoutLog);
            var model = await service.BuildAsync(valid, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal("packet.open.detail", Assert.Single(model.Items).CommandId);
            Assert.True(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("插件菜单 provider plugin.slow 超出预算 5 ms，已跳过。", warning, StringComparison.Ordinal);
            Assert.True(timeoutLog.HasEvent(LogEvents.ContextMenuProviderFailed));
        }
    }

    [Fact]
    public async Task BuildAsync_DynamicPluginsFalse_SkipsPlugins_AndPluginCapTruncates()
    {
        var core = new TestProvider("core.base", 10, (_, _) => ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [Item("packet.open.detail", ContextMenuSection.Primary, label: "查看详情")]));
        var calls = 0;
        var plugin = new TestProvider("plugin.a", 100, (_, _) =>
        {
            calls++;
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>(
            [
                Item("plugin.first", ContextMenuSection.Plugin, order: 1),
                Item("plugin.second", ContextMenuSection.Plugin, order: 2),
            ]);
        });
        var noDynamic = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 1,
            Attributes: Attrs(("dynamicPlugins", "false")));

        {
            var service = new ContextMenuService([core, plugin]);
            var model = await service.BuildAsync(noDynamic, ContextMenuTrigger.SecondaryClick, Ct);
            Assert.Equal("packet.open.detail", Assert.Single(model.Items).CommandId);
            Assert.False(model.Degraded);
            Assert.Equal(0, calls);
            Assert.Contains("当前宿主不支持动态插件", Assert.Single(model.EffectiveWarnings), StringComparison.Ordinal);
        }

        {
            var service = new ContextMenuService([core, plugin], options: new ContextMenuOptions(MaxPluginItems: 1));
            var model = await service.BuildAsync(
                new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: 1),
                ContextMenuTrigger.SecondaryClick,
                Ct);
            Assert.Equal(["packet.open.detail", "plugin.first"], model.Items.Select(item => item.CommandId).ToArray());
            Assert.True(model.Degraded);
            var warning = Assert.Single(model.EffectiveWarnings);
            Assert.Contains("插件菜单项超过上限 1，已截断 1 项。", warning, StringComparison.Ordinal);
        }
    }

    private static async Task AssertInvalidAsync(ContextMenuService service, ContextMenuTarget target)
    {
        var error = await Assert.ThrowsAsync<NetLensException>(() =>
            service.BuildAsync(target, ContextMenuTrigger.SecondaryClick, Ct));
        Assert.Equal("ctx.invalid_target", error.Error.Code);
        Assert.Equal(ErrorKind.Validation, error.Error.Kind);
    }

    private static void AssertState(
        IReadOnlyList<ContextMenuItem> items,
        string commandId,
        ContextMenuItemState state,
        string? reason = null)
    {
        var item = items.Single(candidate => candidate.CommandId == commandId);
        Assert.Equal(state, item.State);
        if (reason is not null)
        {
            Assert.Equal(reason, item.DisabledReason);
        }
    }

    [Fact]
    public async Task TlsToolsProvider_AddsPluginGroup_AndDisablesForNonTls()
    {
        var provider = new TlsToolsContextMenuProvider();
        Assert.Equal("acme.tls-tools", provider.Id);
        Assert.Equal(100, provider.Priority);

        var nonTls = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 7,
            Attributes: Attrs(("hasPayload", "true"), ("writable", "true"), ("persisted", "true"), ("isTls", "false")));
        var direct = await provider.ContributeAsync(Ctx(nonTls), Ct);
        Assert.Equal(2, direct.Count);
        Assert.All(direct, item =>
        {
            Assert.Equal(ContextMenuSection.Plugin, item.Section);
            Assert.Equal(ContextMenuItemState.Disabled, item.State);
            Assert.Equal("非 TLS 会话", item.DisabledReason);
        });
        Assert.Equal("查看 TLS 证书链（ACME 插件）", direct[0].Label);
        Assert.Equal("cube", direct[0].IconKey);
        Assert.Equal("导出证书 PEM（ACME 插件）", direct[1].Label);
        Assert.Equal("share", direct[1].IconKey);

        var wrongKind = await provider.ContributeAsync(Ctx(new ContextMenuTarget(ContextMenuTargetKind.ExchangeRow, ExchangeId: 1)), Ct);
        Assert.Empty(wrongKind);

        var service = new ContextMenuService([new PacketContextMenuProvider(), provider]);
        var model = await service.BuildAsync(nonTls, ContextMenuTrigger.SecondaryClick, Ct);
        Assert.Equal(20, model.Items.Count);
        var chain = model.Items.Single(item => item.CommandId == TlsToolsContextMenuProvider.ChainCommandId);
        Assert.Equal("acme.tls-tools", chain.Owner);
        Assert.Equal(ContextMenuItemState.Disabled, chain.State);
        Assert.Equal("非 TLS 会话", chain.DisabledReason);
        Assert.False(model.Degraded);

        var tls = new ContextMenuTarget(
            ContextMenuTargetKind.PacketRow,
            PacketId: 7,
            Attributes: Attrs(("hasPayload", "true"), ("writable", "true"), ("persisted", "true"), ("isTls", "true")));
        var tlsModel = await service.BuildAsync(tls, ContextMenuTrigger.SecondaryClick, Ct);
        Assert.All(
            tlsModel.Items.Where(item => item.Owner == TlsToolsContextMenuProvider.PluginId),
            item => Assert.Equal(ContextMenuItemState.Enabled, item.State));
    }

    private static ContextMenuContext Ctx(
        ContextMenuTarget target,
        string[]? modules = null,
        string? appName = null) =>
        new(target, ContextMenuTrigger.SecondaryClick, Modules(modules ?? []), appName);

    private static HashSet<string> Modules(params string[] ids) =>
        new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> Attrs(params (string Key, string Value)[] pairs)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in pairs)
        {
            result[key] = value;
        }

        return result;
    }

    private static ContextMenuItem Item(
        string commandId,
        ContextMenuSection section,
        int order = 0,
        string? label = null,
        ContextMenuItemState state = ContextMenuItemState.Enabled,
        string? disabledReason = null,
        string owner = ContextMenuOptions.CoreOwner,
        IReadOnlyList<ContextMenuItem>? children = null) =>
        new(
            commandId,
            label ?? commandId,
            section,
            order,
            State: state,
            DisabledReason: disabledReason,
            Children: children,
            Owner: owner);

    private sealed class TestProvider(
        string id,
        int priority,
        Func<ContextMenuContext, CancellationToken, ValueTask<IReadOnlyList<ContextMenuItem>>> handler) : IContextMenuProvider
    {
        public string Id => id;

        public int Priority => priority;

        public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct) =>
            handler(ctx, ct);
    }
}
