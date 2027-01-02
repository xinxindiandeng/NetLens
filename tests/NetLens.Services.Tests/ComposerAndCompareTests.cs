namespace NetLens.Services.Tests;

using System.Net;
using System.Text;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Codec;
using NetLens.Services.Replay;
using Xunit;

/// <summary>发送器服务 / 封包比对服务与对应应用用例（发送方案 CRUD、发送、比对分页）。</summary>
public sealed class ComposerAndCompareTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ComposerService_Send_ValidatesResolvesAndDelegatesToSender()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var sender = new RecordingSender(clock);
        var service = new ComposerService(sender, clock);

        var ok = await service.SendAsync(new ComposerSendRequest(SendTransport.Udp, "127.0.0.1", 9000, "48 65-6c 6c 6f", 3, 10), Ct);
        Assert.True(ok.IsSuccess);
        var plan = Assert.IsType<SendPlan>(sender.Last);
        Assert.Equal(SendTransport.Udp, plan.Transport);
        Assert.Equal(9000, plan.Target.Port);
        Assert.Equal(IPAddress.Loopback, plan.Target.Address);
        Assert.Equal("Hello", Encoding.ASCII.GetString(plan.Payload));
        Assert.Equal(3, plan.RepeatCount);
        Assert.Equal(TimeSpan.FromMilliseconds(10), plan.Interval);
        Assert.Equal(3, ok.Value!.SentCount);
        Assert.Equal(15, ok.Value.BytesSent);

        var raw = await service.SendAsync(new ComposerSendRequest(SendTransport.Raw, "127.0.0.1", 80, "00"), Ct);
        Assert.False(raw.IsSuccess);
        Assert.Equal("composer.unsupported_transport", raw.Error!.Code);
        Assert.Equal(ErrorKind.Unsupported, raw.Error.Kind);

        var badHost = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "  ", 80, "00"), Ct);
        Assert.Equal("composer.invalid_host", badHost.Error!.Code);
        var badPort = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 0, "00"), Ct);
        Assert.Equal("composer.invalid_port", badPort.Error!.Code);
        var oddHex = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, "4"), Ct);
        Assert.Equal("composer.invalid_payload", oddHex.Error!.Code);
        var badHex = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, "zz"), Ct);
        Assert.Equal("composer.invalid_payload", badHex.Error!.Code);
        var emptyHex = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, " - "), Ct);
        Assert.Equal("composer.invalid_payload", emptyHex.Error!.Code);
        var badRepeat = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, "00", 1001), Ct);
        Assert.Equal("composer.invalid_repeat", badRepeat.Error!.Code);
        var badInterval = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, "00", 1, -1), Ct);
        Assert.Equal("composer.invalid_interval", badInterval.Error!.Code);

        sender.Throw = true;
        var thrown = await service.SendAsync(new ComposerSendRequest(SendTransport.Tcp, "127.0.0.1", 80, "00"), Ct);
        Assert.False(thrown.IsSuccess);
        Assert.Equal("composer.send_failed", thrown.Error!.Code);
    }

    [Fact]
    public void ComposerService_Schemes_CrudValidationAndPersistence()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "config", "composer-schemes.json");
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var service = new ComposerService(new RecordingSender(clock), clock, path);

        Assert.Empty(service.ListSchemes());
        Assert.Equal(path, service.SchemesPath);

        var saved = service.SaveScheme(new SenderScheme("", " 回显 ", SendTransport.Udp, " 127.0.0.1 ", 9000, "48 65-6c 6c 6f", 2, 5));
        Assert.NotEmpty(saved.Id);
        Assert.Equal("回显", saved.Name);
        Assert.Equal("127.0.0.1", saved.Host);
        Assert.Equal("48656c6c6f", saved.PayloadHex);
        Assert.Single(service.ListSchemes());

        var updated = service.SaveScheme(saved with { Name = "回显2", RepeatCount = 4 });
        Assert.Equal(saved.Id, updated.Id);
        Assert.Single(service.ListSchemes());
        Assert.Equal("回显2", service.ListSchemes()[0].Name);

        var noName = Assert.Throws<NetLensException>(() => service.SaveScheme(saved with { Name = " " }));
        Assert.Equal("composer.invalid_name", noName.Code);
        var badPayload = Assert.Throws<NetLensException>(() => service.SaveScheme(saved with { PayloadHex = "xyz" }));
        Assert.Equal("composer.invalid_payload", badPayload.Code);
        var raw = Assert.Throws<NetLensException>(() => service.SaveScheme(saved with { Transport = SendTransport.Raw }));
        Assert.Equal("composer.unsupported_transport", raw.Code);

        var second = service.SaveScheme(new SenderScheme("", "DNS 查询", SendTransport.Udp, "127.0.0.1", 53, "0000", 1, 0));
        Assert.Equal(2, service.ListSchemes().Count);

        var reloaded = new ComposerService(new RecordingSender(clock), clock, path);
        Assert.Equal(2, reloaded.ListSchemes().Count);
        Assert.Contains(reloaded.ListSchemes(), item => item.Id == second.Id && item.Name == "DNS 查询" && item.Port == 53);

        Assert.True(reloaded.DeleteScheme(second.Id));
        Assert.False(reloaded.DeleteScheme(second.Id));
        Assert.False(reloaded.DeleteScheme(" "));
        var afterDelete = new ComposerService(new RecordingSender(clock), clock, path);
        Assert.Single(afterDelete.ListSchemes());

        var memoryOnly = new ComposerService(new RecordingSender(clock), clock);
        memoryOnly.SaveScheme(new SenderScheme("fixed", "内存", SendTransport.Tcp, "127.0.0.1", 80, "00"));
        Assert.Single(memoryOnly.ListSchemes());
        Assert.Null(memoryOnly.SchemesPath);
    }

    [Fact]
    public async Task PacketCompareService_AndCompareUseCase_Work()
    {
        var useCase = new ComparePacketsUseCase(new UseCaseRunner());
        var compared = await useCase.ExecuteAsync(new ComparePacketsCommand("a\nb\nc", "a\nX\nc"), Ct);
        Assert.True(compared.IsSuccess);
        var dto = compared.Value!;
        Assert.False(dto.Identical);
        Assert.Equal(1, dto.Added);
        Assert.Equal(1, dto.Removed);
        Assert.Equal(3, dto.TotalBlocks);
        Assert.Equal(0, dto.PageIndex);
        Assert.Equal(1, dto.PageCount);
        Assert.Contains(dto.Blocks, block => block.Kind == "change" && block.LeftStart == 1 && block.RightStart == 1);

        var paged = await useCase.ExecuteAsync(new ComparePacketsCommand("a\nb\nc", "a\nX\nc", PageIndex: 1, PageSize: 1), Ct);
        Assert.True(paged.IsSuccess);
        Assert.Equal(1, paged.Value!.PageIndex);
        Assert.Equal(3, paged.Value.PageCount);
        Assert.Single(paged.Value.Blocks);

        var clamped = await useCase.ExecuteAsync(new ComparePacketsCommand("a", "a", PageIndex: -5, PageSize: 2), Ct);
        Assert.True(clamped.IsSuccess);
        Assert.True(clamped.Value!.Identical);
        Assert.Equal(0, clamped.Value.PageIndex);

        var badSize = await useCase.ExecuteAsync(new ComparePacketsCommand("a", "b", PageSize: 0), Ct);
        Assert.False(badSize.IsSuccess);
        Assert.Equal("app.compare.invalid_page_size", badSize.Error!.Code);
        var tooLarge = await useCase.ExecuteAsync(new ComparePacketsCommand("a", "b", PageSize: ComparePacketsUseCase.MaxPageSize + 1), Ct);
        Assert.Equal("app.compare.invalid_page_size", tooLarge.Error!.Code);

        var empty = PacketCompareService.Page(PacketCompareService.Compare(string.Empty, string.Empty), 0);
        Assert.Equal(1, empty.PageCount);
        Assert.Empty(empty.Blocks);
        Assert.Throws<ArgumentOutOfRangeException>(() => PacketCompareService.Page(PacketCompareService.Compare("a", "b"), 0, 0));
    }

    [Fact]
    public async Task SenderSchemeUseCases_ListSaveDelete_AndSendUseCase_Work()
    {
        using var dir = new TempDirectory();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var path = Path.Combine(dir.Path, "config", "composer-schemes.json");
        var service = new ComposerService(new RecordingSender(clock), clock, path);
        var runner = new UseCaseRunner(null, clock);
        var schemes = new ManageSenderSchemesUseCase(service, runner);
        var sender = new SendPacketsUseCase(service, runner);

        Assert.True((await schemes.ListAsync(Ct)).IsSuccess);
        Assert.Empty((await schemes.ListAsync(Ct)).Value!);

        var saved = await schemes.SaveAsync(new SaveSenderSchemeCommand(new SenderSchemeDto("", " 回显测试 ", "udp", "127.0.0.1", 9000, "48 65 6c 6c 6f", 2, 5)), Ct);
        Assert.True(saved.IsSuccess);
        Assert.NotEmpty(saved.Value!.Id);
        Assert.Equal("回显测试", saved.Value.Name);
        Assert.Equal("udp", saved.Value.Transport);
        Assert.Equal("48656c6c6f", saved.Value.PayloadHex);
        Assert.Equal(2, saved.Value.RepeatCount);
        Assert.Equal(5, saved.Value.IntervalMs);

        var listed = await schemes.ListAsync(Ct);
        Assert.True(listed.IsSuccess);
        Assert.Single(listed.Value!);

        var badName = await schemes.SaveAsync(new SaveSenderSchemeCommand(new SenderSchemeDto("", " ", "udp", "127.0.0.1", 9000, "00")), Ct);
        Assert.False(badName.IsSuccess);
        Assert.Equal("composer.invalid_name", badName.Error!.Code);
        var badTransport = await schemes.SaveAsync(new SaveSenderSchemeCommand(new SenderSchemeDto("", "x", "xyz", "127.0.0.1", 9000, "00")), Ct);
        Assert.False(badTransport.IsSuccess);
        Assert.Equal("composer.invalid_transport", badTransport.Error!.Code);
        var rawTransport = await schemes.SaveAsync(new SaveSenderSchemeCommand(new SenderSchemeDto("", "x", "raw", "127.0.0.1", 9000, "00")), Ct);
        Assert.False(rawTransport.IsSuccess);
        Assert.Equal("composer.unsupported_transport", rawTransport.Error!.Code);

        var deleted = await schemes.DeleteAsync(new DeleteSenderSchemeCommand(saved.Value.Id), Ct);
        Assert.True(deleted.IsSuccess);
        Assert.True(deleted.Value);
        var deletedAgain = await schemes.DeleteAsync(new DeleteSenderSchemeCommand(saved.Value.Id), Ct);
        Assert.False(deletedAgain.Value);

        var sent = await sender.SendAsync(new SendPacketCommand("tcp", "127.0.0.1", 8080, "6869", 2, 0), Ct);
        Assert.True(sent.IsSuccess);
        Assert.Equal(2, sent.Value!.SentCount);
        Assert.Equal(0, sent.Value.FailedCount);
        Assert.Equal(4, sent.Value.BytesSent);
        Assert.Equal(0d, sent.Value.ElapsedMs);

        var badSendTransport = await sender.SendAsync(new SendPacketCommand("nope", "127.0.0.1", 8080, "6869"), Ct);
        Assert.False(badSendTransport.IsSuccess);
        Assert.Equal("composer.invalid_transport", badSendTransport.Error!.Code);
        var badPort = await sender.SendAsync(new SendPacketCommand("udp", "127.0.0.1", 70000, "6869"), Ct);
        Assert.False(badPort.IsSuccess);
        Assert.Equal("composer.invalid_port", badPort.Error!.Code);
    }

    [Fact]
    public async Task SenderSchemes_ImportExport_RoundTripsAndRejectsInvalidBatches()
    {
        using var dir = new TempDirectory();
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero));
        var source = new ComposerService(new RecordingSender(clock), clock, Path.Combine(dir.Path, "a.json"));
        source.SaveScheme(new SenderScheme("", "回显", SendTransport.Udp, "127.0.0.1", 9000, "48 65 6c", 2, 5));
        source.SaveScheme(new SenderScheme("", "DNS", SendTransport.Udp, "127.0.0.1", 53, "0000"));

        var json = source.ExportSchemesJson();
        Assert.StartsWith("[", json.TrimStart(), StringComparison.Ordinal);
        Assert.Contains("\"payloadHex\"", json, StringComparison.Ordinal);

        var target = new ComposerService(new RecordingSender(clock), clock, Path.Combine(dir.Path, "b.json"));
        var schemes = new ManageSenderSchemesUseCase(target, new UseCaseRunner(null, clock));
        var imported = await schemes.ImportJsonAsync(new ImportSenderSchemesCommand(json), Ct);
        Assert.True(imported.IsSuccess, imported.Error?.Message);
        Assert.Equal(2, imported.Value);
        Assert.Equal(2, (await schemes.ListAsync(Ct)).Value!.Count);

        // 导出再导入等价：Id 保持不变（同 Id 覆盖而非重复追加）。
        var again = await schemes.ImportJsonAsync(new ImportSenderSchemesCommand((await schemes.ExportJsonAsync(Ct)).Value!), Ct);
        Assert.Equal(2, again.Value);
        Assert.Equal(2, (await schemes.ListAsync(Ct)).Value!.Count);

        var badJson = await schemes.ImportJsonAsync(new ImportSenderSchemesCommand("{ not json"), Ct);
        Assert.False(badJson.IsSuccess);
        Assert.Equal("composer.invalid_scheme_file", badJson.Error!.Code);
        var empty = await schemes.ImportJsonAsync(new ImportSenderSchemesCommand("[]"), Ct);
        Assert.Equal("composer.empty_scheme_file", empty.Error!.Code);

        // 任一条目非法 → 整批拒绝，已有方案不受影响。
        const string mixed = """
            [
              { "id": "", "name": "新增", "transport": "Tcp", "host": "127.0.0.1", "port": 80, "payloadHex": "00", "repeatCount": 1, "intervalMs": 0 },
              { "id": "", "name": " ", "transport": "Tcp", "host": "127.0.0.1", "port": 80, "payloadHex": "00", "repeatCount": 1, "intervalMs": 0 }
            ]
            """;
        var rejected = await schemes.ImportJsonAsync(new ImportSenderSchemesCommand(mixed), Ct);
        Assert.False(rejected.IsSuccess);
        Assert.Equal("composer.invalid_name", rejected.Error!.Code);
        Assert.Equal(2, (await schemes.ListAsync(Ct)).Value!.Count);
    }

    private sealed class RecordingSender(IClock clock) : IPacketSender
    {
        public SendPlan? Last { get; private set; }

        public bool Throw { get; set; }

        public Task<Result<SendResult>> SendAsync(SendPlan plan, CancellationToken ct)
        {
            Last = plan;
            if (Throw)
            {
                throw new InvalidOperationException("socket closed");
            }

            return Task.FromResult(Result<SendResult>.Success(new SendResult(
                plan.Id,
                plan.Transport,
                plan.RepeatCount,
                0,
                (long)plan.Payload.Length * plan.RepeatCount,
                TimeSpan.Zero,
                false,
                clock.UtcNow)));
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-composer-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // 忽略清理失败。
            }
        }
    }
}
