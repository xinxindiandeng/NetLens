namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using NetLens.Application.Dto;
using NetLens.Modules.WeChat;
using NetLens.UI;
using Xunit;

/// <summary>
/// 微信与小程序工作台视图模型测试：合规授权门控（未授权不加载/清空数据）、导入→解包→产物文件→只读预览→删除、
/// V1MMWX 加密包 appid 失败与恢复、空选中与越界路径的失败提示。
/// </summary>
public sealed class WeChatViewModelTests
{
    private const string AppId = "wx0123456789abcdef";

    [Fact]
    public async Task WeChat_ConsentGate_BlocksDataUntilAcceptedAndClearsOnRevoke()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            var changed = new List<string?>();
            shell.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
            shell.Navigate(ShellPage.WeChat);
            Assert.Equal(vm.StatusText, shell.StatusText);

            // 初始未授权：仅显示授权确认，不读取任何包数据。
            Assert.False(vm.IsConsentAccepted);
            Assert.True(vm.NeedsConsent);
            Assert.False(vm.CanManage);
            Assert.False(vm.CanUnpackSelected);
            Assert.Empty(vm.Packages);
            Assert.Contains("微信", vm.StatusText, StringComparison.Ordinal);

            await vm.LoadAsync(ct);
            Assert.True(vm.NeedsConsent);
            Assert.Empty(vm.Packages);
            Assert.Contains("未授权", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal(vm.StatusText, shell.StatusText);
            Assert.Contains(nameof(ShellViewModel.StatusText), changed);

            // 未授权时导入被门禁拒绝（WX-2005），列表保持为空。
            var package = Path.Combine(temp, "gate.wxapkg");
            await File.WriteAllBytesAsync(package, BuildPlain(("app.js", "console.log('hi');"u8.ToArray())), ct);
            Assert.Null(await vm.ImportAsync(package, null, ct));
            Assert.Contains("WX-2005", vm.StatusText, StringComparison.Ordinal);
            Assert.Empty(vm.Packages);
            Assert.Null(vm.SelectedPackage);

            // 确认授权后进入工作区（重复加载幂等）。
            Assert.True(await vm.AcceptConsentAsync(ct));
            Assert.True(vm.IsConsentAccepted);
            Assert.False(vm.NeedsConsent);
            Assert.True(vm.CanManage);
            Assert.Contains("已确认授权", vm.StatusText, StringComparison.Ordinal);
            await vm.ActivateAsync(ct);
            Assert.Empty(vm.Packages);

            await vm.RefreshAsync(ct);
            Assert.Contains("已授权 · 尚无小程序包", vm.StatusText, StringComparison.Ordinal);

            // 撤回授权立即清空数据并重新进入未授权状态。
            Assert.True(await vm.RevokeConsentAsync(ct));
            Assert.False(vm.IsConsentAccepted);
            Assert.False(vm.CanManage);
            Assert.Empty(vm.Packages);
            Assert.Empty(vm.Files);
            Assert.Null(vm.SelectedPackage);
            Assert.Contains("已撤回授权", vm.StatusText, StringComparison.Ordinal);
            Assert.Null(await vm.ImportAsync(package, null, ct));
            Assert.Contains("WX-2005", vm.StatusText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WeChat_PlainPackage_ImportUnpackPreviewAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            Assert.True(await vm.AcceptConsentAsync(ct));

            var appJs = "console.log('hi');"u8.ToArray();
            var binary = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
            var packagePath = Path.Combine(temp, "plain.wxapkg");
            await File.WriteAllBytesAsync(packagePath, BuildPlain(("app.js", appJs), ("data.bin", binary)), ct);

            var imported = await vm.ImportAsync(packagePath, null, ct);
            Assert.NotNull(imported);
            Assert.Equal("PlainWxapkg", imported.Format);
            Assert.Equal("Discovered", imported.Status);
            Assert.Single(vm.Packages);
            Assert.Equal(imported.Id, vm.SelectedPackage?.Id);
            Assert.Equal(string.Empty, vm.AppIdInput);
            Assert.Contains("已导入：plain", vm.StatusText, StringComparison.Ordinal);
            Assert.True(vm.HasSelectedPackage);
            Assert.True(vm.CanUnpackSelected); // 已授权且已选中即可解包

            // 解包后自动刷新包状态并加载产物文件。
            Assert.True(await vm.UnpackSelectedAsync(overwrite: false, ct));
            Assert.Contains("已解包：2 个文件", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal("Unpacked", vm.SelectedPackage?.Status);
            Assert.Equal("Unpacked", vm.Packages[0].Status);
            Assert.True(vm.CanUnpackSelected);
            Assert.Equal(2, vm.Files.Count);
            var appFile = Assert.Single(vm.Files, file => file.Path == "app.js");
            var binFile = Assert.Single(vm.Files, file => file.Path == "data.bin");
            Assert.Equal("JavaScript", appFile.Kind);
            Assert.Equal("Other", binFile.Kind);
            Assert.Null(vm.SelectedFile);
            Assert.Equal(string.Empty, vm.FilePreviewText);

            // 文本文件：按严格 UTF-8 解码显示原文。
            Assert.True(await vm.OpenFileAsync(appFile, ct));
            Assert.Equal(appFile.Path, vm.SelectedFile?.Path);
            Assert.True(vm.IsTextFile);
            Assert.False(vm.IsFileBinary);
            Assert.False(vm.IsFileTruncated);
            Assert.Equal("console.log('hi');", vm.FileContent);
            Assert.Equal("console.log('hi');", vm.FilePreviewText);
            Assert.Contains("已打开：app.js", vm.StatusText, StringComparison.Ordinal);

            // 二进制文件：不按文本展示，给出字节数占位说明。
            Assert.True(await vm.OpenFileAsync(binFile, ct));
            Assert.True(vm.IsFileBinary);
            Assert.False(vm.IsTextFile);
            Assert.Equal(string.Empty, vm.FileContent);
            Assert.Equal($"二进制文件（{binary.Length} 字节），暂不按文本展示。", vm.FilePreviewText);
            Assert.Contains("二进制文件：data.bin", vm.StatusText, StringComparison.Ordinal);

            // 越界路径被拒绝（WX-3004），预览清空但包仍选中。
            Assert.False(await vm.OpenFileAsync(new MiniProgramFileDto("../evil.js", 1, new string('0', 64), "Other"), ct));
            Assert.Contains("WX-3004", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal(string.Empty, vm.FilePreviewText);

            // 删除：移除记录与产物目录，清空文件与选中态。
            Assert.True(await vm.DeleteSelectedAsync(ct));
            Assert.Empty(vm.Packages);
            Assert.Empty(vm.Files);
            Assert.Null(vm.SelectedPackage);
            Assert.Null(vm.SelectedFile);
            Assert.Equal(string.Empty, vm.FilePreviewText);
            Assert.Contains("已删除：plain", vm.StatusText, StringComparison.Ordinal);
            var artifactDir = Path.Combine(temp, "data", "wechat", "packages", imported.Id);
            Assert.False(Directory.Exists(artifactDir));

            // 无选中时再次删除：给出提示而非抛异常。
            Assert.False(await vm.DeleteSelectedAsync(ct));
            Assert.Contains("请先选择要删除的小程序包", vm.StatusText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WeChat_EncryptedPackage_AppIdFailureThenRecovery()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            Assert.True(await vm.AcceptConsentAsync(ct));

            // 导入时登记 appid：界面自动回填，解包直接成功并标记已解密。
            var encryptedPath = Path.Combine(temp, "enc.wxapkg");
            await File.WriteAllBytesAsync(
                encryptedPath,
                V1MmwxDecryptor.EncryptForTesting(BuildEncryptablePlain(("app.js", "console.log(1);"u8.ToArray())), AppId),
                ct);
            var encrypted = await vm.ImportAsync(encryptedPath, AppId, ct);
            Assert.NotNull(encrypted);
            Assert.Equal("V1Mmwx", encrypted.Format);
            Assert.Equal(AppId, vm.AppIdInput);
            Assert.True(await vm.UnpackSelectedAsync(overwrite: false, ct));
            Assert.Contains("已解密：是", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal(2, vm.Files.Count);

            // 第二个包未登记 appid：手动填错 appid 解包失败（WX-3002），包状态变为 Failed 且不加载文件。
            var noIdPath = Path.Combine(temp, "noid.wxapkg");
            await File.WriteAllBytesAsync(
                noIdPath,
                V1MmwxDecryptor.EncryptForTesting(BuildEncryptablePlain(("index.js", "console.log(2);"u8.ToArray())), AppId),
                ct);
            var noId = await vm.ImportAsync(noIdPath, null, ct);
            Assert.NotNull(noId);
            Assert.Equal(string.Empty, vm.AppIdInput);
            Assert.Equal(2, vm.Packages.Count);
            Assert.Equal(noId.Id, vm.SelectedPackage?.Id);

            vm.AppIdInput = "wx0000000000000000";
            Assert.False(await vm.UnpackSelectedAsync(overwrite: true, ct));
            Assert.Contains("WX-3002", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal("Failed", vm.SelectedPackage?.Status);
            Assert.Empty(vm.Files);

            // 修正 appid 后重试成功：状态恢复为 Unpacked 并加载文件。
            vm.AppIdInput = AppId;
            Assert.True(await vm.UnpackSelectedAsync(overwrite: true, ct));
            Assert.Contains("已解密：是", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal("Unpacked", vm.SelectedPackage?.Status);
            Assert.Equal(2, vm.Files.Count);
            var index = Assert.Single(vm.Files, file => file.Path == "index.js");
            Assert.True(await vm.OpenFileAsync(index, ct));
            Assert.Equal("console.log(2);", vm.FilePreviewText);

            // 切回已解包的第一个包：自动回填 appid 并加载其产物文件。
            var first = Assert.Single(vm.Packages, package => package.Id == encrypted.Id);
            await vm.SelectPackageAsync(first, ct);
            Assert.Equal(AppId, vm.AppIdInput);
            Assert.Equal(2, vm.Files.Count);
            Assert.Equal(first.Id, vm.SelectedPackage?.Id);
        });
    }

    [Fact]
    public async Task WeChat_Guards_NoSelectionMissingFileAndNonUnpackedPackage()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            Assert.True(await vm.AcceptConsentAsync(ct));

            // 空选中：解包 / 删除 / 打开文件均返回 false 并给出中文提示。
            Assert.False(await vm.UnpackSelectedAsync(false, ct));
            Assert.Contains("请先选择要解包的小程序包", vm.StatusText, StringComparison.Ordinal);
            Assert.False(await vm.DeleteSelectedAsync(ct));
            Assert.Contains("请先选择要删除的小程序包", vm.StatusText, StringComparison.Ordinal);
            Assert.False(await vm.OpenFileAsync(new MiniProgramFileDto("app.js", 1, new string('0', 64), "JavaScript"), ct));
            Assert.Contains("请先选择小程序包", vm.StatusText, StringComparison.Ordinal);

            // 导入不存在的文件：返回 null 且状态含 WX-2003，列表不变。
            Assert.Null(await vm.ImportAsync(Path.Combine(temp, "missing.wxapkg"), null, ct));
            Assert.Contains("WX-2003", vm.StatusText, StringComparison.Ordinal);
            Assert.Empty(vm.Packages);

            // 两个包：第一个解包成功，第二个仅导入未解包；切换选中时未解包包不加载文件。
            var firstPath = Path.Combine(temp, "first.wxapkg");
            await File.WriteAllBytesAsync(firstPath, BuildPlain(("app.js", "console.log('first');"u8.ToArray())), ct);
            var first = await vm.ImportAsync(firstPath, null, ct);
            Assert.NotNull(first);
            Assert.True(await vm.UnpackSelectedAsync(false, ct));
            Assert.Single(vm.Files);

            var secondPath = Path.Combine(temp, "second.wxapkg");
            await File.WriteAllBytesAsync(secondPath, BuildPlain(("index.js", "console.log('second');"u8.ToArray())), ct);
            var second = await vm.ImportAsync(secondPath, null, ct);
            Assert.NotNull(second);
            Assert.Equal(2, vm.Packages.Count);
            Assert.Equal(second.Id, vm.Packages[0].Id);
            Assert.Equal(second.Id, vm.SelectedPackage?.Id);
            Assert.Empty(vm.Files);

            await vm.SelectPackageAsync(second, ct);
            Assert.Equal(second.Id, vm.SelectedPackage?.Id);
            Assert.Empty(vm.Files);
            Assert.True(vm.CanUnpackSelected);

            // 列表刷新后同一包的状态已变为 Unpacked，按列表中的最新条目点选才会加载文件。
            var firstCurrent = Assert.Single(vm.Packages, package => package.Id == first.Id);
            await vm.SelectPackageAsync(firstCurrent, ct);
            Assert.Equal(first.Id, vm.SelectedPackage?.Id);
            Assert.Single(vm.Files);

            // 清空选中：文件列表与预览同步清空。
            await vm.SelectPackageAsync(null, ct);
            Assert.Null(vm.SelectedPackage);
            Assert.False(vm.HasSelectedPackage);
            Assert.Empty(vm.Files);
            Assert.Equal(string.Empty, vm.FilePreviewText);
        });
    }

    [Fact]
    public async Task WeChat_BeautifyRisksAndRetention()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            Assert.True(await vm.AcceptConsentAsync(ct));

            var appJson = "{\"pages\":[\"pages/index/index\"],\"window\":{\"navigationBarTitleText\":\"演示\"}}"u8.ToArray();
            var appJs = "wx.request({ url: 'http://example.com/api' }); eval('1');"u8.ToArray();
            var packagePath = Path.Combine(temp, "insight.wxapkg");
            await File.WriteAllBytesAsync(packagePath, BuildPlain(("app.json", appJson), ("app.js", appJs)), ct);
            Assert.NotNull(await vm.ImportAsync(packagePath, null, ct));
            Assert.True(await vm.UnpackSelectedAsync(overwrite: false, ct));

            // 美化：JSON 按缩进重排；打开文件时先回到原始视图。
            var json = Assert.Single(vm.Files, file => file.Path == "app.json");
            Assert.True(await vm.OpenFileAsync(json, ct));
            Assert.False(vm.IsBeautified);
            Assert.True(await vm.BeautifyAsync(ct));
            Assert.True(vm.IsBeautified);
            Assert.Contains("\n  \"pages\": [", vm.FilePreviewText, StringComparison.Ordinal);
            Assert.Equal(string.Empty, vm.PreviewNotice);

            // JS 不做美化：原样返回并给出说明。
            var js = Assert.Single(vm.Files, file => file.Path == "app.js");
            Assert.True(await vm.OpenFileAsync(js, ct));
            Assert.False(vm.IsBeautified);
            Assert.True(await vm.BeautifyAsync(ct));
            Assert.Contains("eval", vm.FilePreviewText, StringComparison.Ordinal);
            Assert.False(string.IsNullOrEmpty(vm.PreviewNotice));

            // 风险扫描：明文 HTTP 与动态执行各命中一条，摘要按等级计数。
            Assert.False(vm.HasRisks);
            Assert.True(vm.CanScanRisks);
            Assert.True(await vm.ScanRisksAsync(ct));
            Assert.True(vm.HasRisks);
            Assert.Contains(vm.Risks, risk => risk.RuleId == "wx.risk.plain-http");
            Assert.Contains(vm.Risks, risk => risk.RuleId == "wx.risk.dynamic-exec");
            Assert.Contains("命中", vm.RiskSummary, StringComparison.Ordinal);

            // 保留清理：未超上限不删；上限设为 1 时删掉较旧的那个包并同步列表与风险。
            var secondPath = Path.Combine(temp, "insight2.wxapkg");
            await File.WriteAllBytesAsync(secondPath, BuildPlain(("app.js", "console.log(2);"u8.ToArray())), ct);
            Assert.NotNull(await vm.ImportAsync(secondPath, null, ct));
            Assert.Equal(0, await vm.ApplyRetentionAsync(20, 0, ct));
            Assert.Contains("无需清理", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal(2, vm.Packages.Count);
            Assert.Equal(1, await vm.ApplyRetentionAsync(1, 0, ct));
            Assert.Single(vm.Packages);
            Assert.False(vm.HasRisks);
            Assert.Contains("已清理 1 个旧包", vm.StatusText, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task WeChat_DiscoversLocalSourcesAndImportsByInferredAppId()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, temp) =>
        {
            var vm = shell.WeChat;
            Assert.True(await vm.AcceptConsentAsync(ct));

            // 模拟微信目录结构：<root>/<appid>/<版本>/__APP__.wxapkg
            const string appId = "wx0123456789abcdef";
            var versionDir = Path.Combine(temp, "wxsrc", appId, "3");
            Directory.CreateDirectory(versionDir);
            await File.WriteAllBytesAsync(Path.Combine(versionDir, "__APP__.wxapkg"), BuildPlain(("app.js", "console.log(1);"u8.ToArray())), ct);

            Assert.False(vm.HasSources);
            Assert.True(await vm.DiscoverSourcesAsync([Path.Combine(temp, "wxsrc")], ct));
            Assert.True(vm.HasSources);
            var source = Assert.Single(vm.Sources);
            Assert.Equal(appId, source.AppId);
            Assert.Equal(3, source.Version);

            // 点选即导入（appid 用路径推断值），导入成功后从候选列表移除。
            Assert.NotNull(await vm.ImportSourceAsync(source, ct));
            Assert.False(vm.HasSources);
            Assert.Equal(appId, Assert.Single(vm.Packages).AppId);
        });
    }

    [Fact]
    public async Task WeChat_MatchTraffic_GatesOnConsentAndReportsEmptySessionsInChinese()
    {
        var ct = TestContext.Current.CancellationToken;
        await RunAsync(async (shell, _) =>
        {
            var vm = shell.WeChat;
            Assert.Equal("授权未确认 · 包 0（已解包 0） · 候选 0 · 高危 0 · 关联流量 0", vm.EnvironmentText);

            // 未授权：直接拒绝，不清空也不请求。
            Assert.False(await vm.MatchTrafficAsync(ct: ct));
            Assert.Contains("请先确认合规授权", vm.StatusText, StringComparison.Ordinal);
            Assert.False(vm.HasTraffic);

            Assert.True(await vm.AcceptConsentAsync(ct));
            Assert.Contains("关联流量 0", vm.EnvironmentText, StringComparison.Ordinal);

            // 授权后但会话库为空：给出「未找到」而不是报失败。
            Assert.True(await vm.MatchTrafficAsync(ct: ct));
            Assert.Contains("未找到", vm.StatusText, StringComparison.Ordinal);
            Assert.Empty(vm.Traffic);
            Assert.False(vm.HasTraffic);
            Assert.Equal("尚未关联", vm.TrafficSummary);

            // 指定 appid 的提示带上 appid 本身，便于用户核对筛选条件。
            Assert.True(await vm.MatchTrafficAsync(appId: AppId, ct: ct));
            Assert.Contains(AppId, vm.StatusText, StringComparison.Ordinal);
        });
    }

    private static async Task RunAsync(Func<ShellViewModel, string, Task> body)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-ui-wx-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var shell = graph.Get<ShellViewModel>();
            await body(shell, temp);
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
                // 临时目录清理失败（SQLite 句柄延迟释放）不影响测试结论。
            }
        }
    }

    private static byte[] BuildPlain(params (string Name, byte[] Content)[] files)
    {
        var index = new List<byte>();
        AppendInt32(index, files.Length);
        var data = new List<byte>();
        foreach (var (name, content) in files)
        {
            var nameBytes = Encoding.UTF8.GetBytes(name);
            AppendInt32(index, nameBytes.Length);
            index.AddRange(nameBytes);
            AppendInt32(index, data.Count);
            AppendInt32(index, content.Length);
            data.AddRange(content);
        }

        var result = new List<byte> { 0xBE };
        AppendInt32(result, 1);
        AppendInt32(result, index.Count);
        AppendInt32(result, data.Count);
        result.Add(0xED);
        result.AddRange(index);
        result.AddRange(data);
        return [.. result];
    }

    private static byte[] BuildEncryptablePlain(params (string Name, byte[] Content)[] files)
    {
        var all = new List<(string Name, byte[] Content)>(files) { ("static/filler.bin", new byte[1200]) };
        return BuildPlain([.. all]);
    }

    private static void AppendInt32(List<byte> target, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        target.AddRange(buffer.ToArray());
    }
}
