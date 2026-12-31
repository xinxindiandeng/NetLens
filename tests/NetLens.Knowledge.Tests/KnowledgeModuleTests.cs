namespace NetLens.Knowledge.Tests;

using System.Reflection;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Knowledge;
using NetLens.Modules.Knowledge.Geo;
using Xunit;

/// <summary>包知识助手（M18）：离线知识库、特性匹配、引用校验、离线回答与知识缺口。</summary>
public sealed class KnowledgeModuleTests
{
    [Fact]
    public async Task BuiltInData_IsValidWithinBudget_AndLoads()
    {
        var assembly = typeof(KnowledgeModule).Assembly;
        var totalBytes = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(".kb.", StringComparison.Ordinal))
            .Sum(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                return (int)buffer.Length;
            });

        Assert.InRange(totalBytes, 1, 180 * 1024);
        var baseKb = new BuiltInKnowledgeBase();
        Assert.Equal(20, baseKb.ArticleCount);
        Assert.Equal(13, baseKb.BuiltInTraits.Count);
        var paths = await baseKb.GetLearningPathsAsync(null, TestContext.Current.CancellationToken);
        Assert.Equal(3, paths.Count);
        var article = await baseKb.GetArticleAsync("proto.tcp", TestContext.Current.CancellationToken);
        Assert.NotNull(article);
        Assert.Equal("builtin", article!.Source);
        Assert.Contains(article.Sections, section => section.Id == "proto.tcp.overview");
        var tcpArticle = await baseKb.GetArticleAsync("field.tcp.flags.syn", TestContext.Current.CancellationToken);
        Assert.Contains("tcp.flags.syn", tcpArticle!.Tags);
    }

    [Fact]
    public async Task Search_FiltersByProtocolCategoryTags_AndRanksByScore()
    {
        var kb = new BuiltInKnowledgeBase();
        var ct = TestContext.Current.CancellationToken;

        var byText = await kb.SearchAsync(new KnowledgeQuery(Text: "502"), ct);
        Assert.NotEmpty(byText);
        Assert.True(byText[0].Id is "field.http.status.502" or "trouble.http.502");
        Assert.All(byText, article => Assert.Contains("502", string.Join(' ', article.Tags) + article.Title, StringComparison.OrdinalIgnoreCase));

        var byProtocol = await kb.SearchAsync(new KnowledgeQuery(Protocol: ProtocolId.Tcp), ct);
        Assert.NotEmpty(byProtocol);
        Assert.All(byProtocol, article => Assert.Equal("Tcp", article.Protocol));

        var byCategory = await kb.SearchAsync(new KnowledgeQuery(Category: "troubleshooting"), ct);
        Assert.NotEmpty(byCategory);
        Assert.All(byCategory, article => Assert.Equal("troubleshooting", article.Category));

        var byTags = await kb.SearchAsync(new KnowledgeQuery(Tags: ["dns"]), ct);
        Assert.NotEmpty(byTags);
        Assert.All(byTags, article => Assert.Contains("dns", article.Tags, StringComparer.OrdinalIgnoreCase));

        var limited = await kb.SearchAsync(new KnowledgeQuery(Text: "http", MaxResults: 1, IncludeSections: false), ct);
        Assert.Single(limited);
        Assert.Empty(limited[0].Sections);

        var noMatch = await kb.SearchAsync(new KnowledgeQuery(Text: "量子纠缠"), ct);
        Assert.Empty(noMatch);
    }

    [Fact]
    public async Task Providers_RegisterReplaceAndUnregister_AreMergedWithPluginSource()
    {
        var kb = new BuiltInKnowledgeBase();
        var ct = TestContext.Current.CancellationToken;
        var provider = new StubProvider("acme", "ACME 知识包", "1.2.0");
        await kb.RegisterProviderAsync(provider, ct);

        Assert.Equal(21, kb.ArticleCount);
        var found = await kb.SearchAsync(new KnowledgeQuery(Text: "acme-custom-token"), ct);
        var article = Assert.Single(found);
        Assert.Equal("plugin:acme", article.Source);
        Assert.NotNull(await kb.GetArticleAsync(article.Id, ct));
        Assert.Single(kb.ProviderTraits());
        Assert.Contains(await kb.GetLearningPathsAsync("Custom", ct), path => path.Id == "path.acme");

        await kb.RegisterProviderAsync(provider, ct);
        Assert.Equal(21, kb.ArticleCount);

        Assert.True(await kb.UnregisterProviderAsync("acme", ct));
        Assert.Equal(20, kb.ArticleCount);
        Assert.Empty(await kb.SearchAsync(new KnowledgeQuery(Text: "acme-custom-token"), ct));
        Assert.False(await kb.UnregisterProviderAsync("acme", ct));
    }

    [Fact]
    public async Task PacketTraitCatalog_MatchesProtocolsExpertsPayloadAndExchange()
    {
        var ct = TestContext.Current.CancellationToken;
        var catalog = new PacketTraitCatalog();

        var retrans = Packet(1, ProtocolId.Tcp, ProtocolId.Unknown, experts: [new ExpertInfo("tcp.retransmission", "tcp", ExpertSeverity.Warn, "重传")]);
        var retransMatches = await catalog.MatchAsync(retrans, null, null, ct);
        Assert.Contains(retransMatches, match => match.Trait.Id == "trait.tcp.stream");
        Assert.Contains(retransMatches, match => match.Trait.Id == "trait.tcp.retransmission" && match.Evidence.Value == "tcp.analysis.retransmission");

        var httpPayload = "HTTP/1.1 502 Bad Gateway\r\nTransfer-Encoding: chunked\r\nConnection: keep-alive\r\n\r\n0\r\n\r\n"u8.ToArray();
        var http = Packet(2, ProtocolId.Tcp, ProtocolId.Http1, httpPayload);
        var httpMatches = await catalog.MatchAsync(http, null, null, ct);
        Assert.Contains(httpMatches, match => match.Trait.Id == "trait.http.chunked");
        Assert.Contains(httpMatches, match => match.Trait.Id == "trait.http.keepalive");
        Assert.Contains(httpMatches, match => match.Trait.Id == "trait.http.status_5xx" && match.EvidenceSummary.Contains("502", StringComparison.Ordinal));

        var alert = Packet(3, ProtocolId.Tcp, ProtocolId.Tls, [0x15, 0x03, 0x03, 0x00, 0x02, 0x02, 0x28]);
        Assert.Contains(await catalog.MatchAsync(alert, null, null, ct), match => match.Trait.Id == "trait.tls.alert");

        var hello = Packet(4, ProtocolId.Tcp, ProtocolId.Tls, [0x16, 0x03, 0x01, 0x00, 0x05, 0x01, 0x00, 0x00, 0x01, 0x00]);
        Assert.Contains(await catalog.MatchAsync(hello, null, null, ct), match => match.Trait.Id == "trait.tls.client_hello_sni");

        var dns = Packet(5, ProtocolId.Udp, ProtocolId.Dns, null);
        var dnsMatches = await catalog.MatchAsync(dns, null, null, ct);
        Assert.Contains(dnsMatches, match => match.Trait.Id == "trait.udp.datagram");
        Assert.Contains(dnsMatches, match => match.Trait.Id == "trait.dns.query");
        Assert.True(dnsMatches.SequenceEqual(dnsMatches.OrderByDescending(m => m.Confidence)));

        var arp = Packet(6, ProtocolId.Arp, ProtocolId.Unknown, null);
        Assert.Contains(await catalog.MatchAsync(arp, null, null, ct), match => match.Trait.Id == "trait.arp.gratuitous");

        var store = new FakeSessionStore();
        store.Add(retrans);
        var withStore = new PacketTraitCatalog(store);
        Assert.NotEmpty(await withStore.MatchAsync(1, ct));
        Assert.Empty(await withStore.MatchAsync(999, ct));
        Assert.Empty(await catalog.MatchAsync(1, ct));
    }

    [Fact]
    public async Task Assistant_TraitsMode_ReturnsTraitsCitationsAndTopics()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new FakeSessionStore();
        store.Add(Packet(7, ProtocolId.Tcp, ProtocolId.Unknown, experts: [new ExpertInfo("tcp.retransmission", "tcp", ExpertSeverity.Warn, "重传")]));
        var assistant = new KnowledgeAssistant(new BuiltInKnowledgeBase(), new PacketTraitCatalog(store));

        var answer = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Traits, PacketId: 7), ct);

        Assert.Equal(KnowledgeQueryMode.Traits, answer.Mode);
        Assert.False(answer.UsedLlm);
        Assert.Equal(KnowledgeAnswerSource.Offline, answer.Source);
        Assert.Contains(answer.Traits, match => match.Trait.Id == "trait.tcp.retransmission");
        Assert.NotEmpty(answer.Citations);
        Assert.Contains("pkt.tcp.retrans", answer.SuggestedTopicIds);
        Assert.Contains("本包特性", answer.Answer, StringComparison.Ordinal);
        Assert.InRange(answer.Confidence, KnowledgeAssistant.MinTraitConfidence, 0.95);

        var missing = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Traits), ct);
        Assert.Empty(missing.Traits);
        Assert.NotEmpty(missing.Gaps);
    }

    [Fact]
    public async Task Assistant_AskAndSearch_AnswerWithVerifiedCitations_OrRecordGaps()
    {
        var ct = TestContext.Current.CancellationToken;
        var kb = new BuiltInKnowledgeBase();
        var assistant = new KnowledgeAssistant(kb, new PacketTraitCatalog());

        var ask = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Ask, Question: "HTTP 502 可能是什么原因"), ct);
        Assert.False(ask.UsedLlm);
        Assert.Equal(KnowledgeAnswerSource.Offline, ask.Source);
        Assert.NotEmpty(ask.Citations);
        Assert.Contains("[1]", ask.Answer, StringComparison.Ordinal);
        Assert.Contains("502", ask.Answer, StringComparison.Ordinal);
        Assert.NotEmpty(ask.SuggestedTopicIds);
        Assert.Empty(ask.Gaps);
        foreach (var citation in ask.Citations)
        {
            var article = await kb.GetArticleAsync(citation.ArticleId, ct);
            Assert.NotNull(article);
            Assert.Contains(article!.Sections, section => section.Body.Contains(citation.Snippet, StringComparison.Ordinal));
        }

        var unknown = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Ask, Question: "量子纠缠"), ct);
        Assert.Contains("暂无直接条目", unknown.Answer, StringComparison.Ordinal);
        Assert.NotEmpty(unknown.Gaps);
        Assert.Equal(1, assistant.Gaps.Count);

        var search = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.Search, Question: "dns", AllowLlm: true), ct);
        Assert.False(search.UsedLlm);
        Assert.NotEmpty(search.Citations);
        Assert.Contains("检索结果", search.Answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assistant_FieldHelpAndLearningPath_WorkOffline()
    {
        var ct = TestContext.Current.CancellationToken;
        var assistant = new KnowledgeAssistant(new BuiltInKnowledgeBase(), new PacketTraitCatalog());

        var field = await assistant.QueryAsync(
            new PacketKnowledgeQuery(KnowledgeQueryMode.FieldHelp, FieldFilterName: "http.response.code", Protocol: ProtocolId.Http1),
            ct);
        Assert.NotEmpty(field.Citations);
        Assert.Contains("502", field.Answer, StringComparison.Ordinal);
        Assert.Equal(KnowledgeAnswerSource.Offline, field.Source);

        var unknownField = await assistant.QueryAsync(
            new PacketKnowledgeQuery(KnowledgeQueryMode.FieldHelp, FieldFilterName: "foo.bar.baz", Protocol: ProtocolId.Tcp),
            ct);
        Assert.Contains("暂无该字段知识", unknownField.Answer, StringComparison.Ordinal);
        Assert.NotEmpty(unknownField.Gaps);

        var path = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.LearningPath, Protocol: ProtocolId.Http1), ct);
        Assert.Contains("HTTP 入门", path.Answer, StringComparison.Ordinal);
        Assert.Contains("1. ", path.Answer, StringComparison.Ordinal);
        Assert.Contains("proto.http", path.SuggestedTopicIds);
        Assert.NotEmpty(path.Citations);

        var missingPath = await assistant.QueryAsync(new PacketKnowledgeQuery(KnowledgeQueryMode.LearningPath, Protocol: ProtocolId.Redis), ct);
        Assert.Contains("暂无该协议的学习路径", missingPath.Answer, StringComparison.Ordinal);
        Assert.NotEmpty(missingPath.Gaps);
    }

    [Fact]
    public async Task CitationVerifier_RemovesMissingOrMismatchedCitations()
    {
        var ct = TestContext.Current.CancellationToken;
        var kb = new BuiltInKnowledgeBase();
        var article = await kb.GetArticleAsync("proto.tcp", ct);
        var section = article!.Sections[0];
        var validSnippet = section.Body[..10];
        var citations = new List<KnowledgeCitation>
        {
            new("proto.tcp", section.Id, article.Title, validSnippet),
            new("proto.tcp", section.Id, article.Title, validSnippet),
            new("proto.missing", null, "不存在", validSnippet),
            new("proto.tcp", section.Id, article.Title, "不在正文中的片段"),
            new("proto.tcp", "section.missing", article.Title, validSnippet),
        };

        var (kept, removed) = await KnowledgeCitationVerifier.VerifyAsync(citations, kb, ct);

        Assert.Single(kept);
        Assert.Equal(3, removed);
        Assert.Equal(validSnippet, kept[0].Snippet);
    }

    [Fact]
    public void GapRecorder_NormalizesCountsAndBoundsEntries()
    {
        var recorder = new KnowledgeGapRecorder(maxEntries: 2);
        recorder.Record("  HTTP 502   原因 ");
        recorder.Record("http 502 原因");
        recorder.Record("   ");
        recorder.Record("DNS 失败");
        recorder.Record("第三个问题");

        Assert.Equal(2, recorder.Count);
        var snapshot = recorder.Snapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.Equal("http 502 原因", snapshot[0].NormalizedQuestion);
        Assert.Equal(2, snapshot[0].Count);
        Assert.Equal("dns 失败", snapshot[1].NormalizedQuestion);
        Assert.Equal(1, snapshot[1].Count);
    }

    [Fact]
    public void KnowledgeModule_Descriptor_IsOptionalWithBudget()
    {
        var module = new KnowledgeModule();
        Assert.Equal("knowledge", module.Descriptor.Id);
        Assert.False(module.Descriptor.Required);
        Assert.Equal(10240, module.Descriptor.SizeBudgetKB);
        Assert.Equal("NetLens.Modules.Knowledge", module.Descriptor.AssemblyName);
    }

    [Fact]
    public void GeoIpDatabase_ResolvesCountries_AndChineseNames()
    {
        var db = GeoIpDatabase.Shared;
        Assert.True(db.RangeCount > 200_000);
        Assert.Equal(240, db.CountryCount);

        Assert.True(db.TryResolve("8.8.8.8", out var us));
        Assert.Equal("US", us);
        Assert.Equal("美国", GeoIpDatabase.CountryNameZh(us));

        Assert.True(db.TryResolve("180.101.49.44", out var cn));
        Assert.Equal("CN", cn);
        Assert.Equal("中国", GeoIpDatabase.CountryNameZh(cn));

        Assert.True(db.TryResolve(0x01000401u, out var au));
        Assert.Equal("AU", au);
        Assert.Equal("澳大利亚", GeoIpDatabase.CountryNameZh(au));

        Assert.True(db.TryResolve("1.32.192.1", out var hk, out var hkLocation));
        Assert.Equal("CN", hk);
        Assert.Contains("香港", hkLocation, StringComparison.Ordinal);
        Assert.True(db.TryResolve("1.34.0.1", out _, out var twLocation));
        Assert.Contains("台湾", twLocation, StringComparison.Ordinal);
        Assert.Equal("中国澳门", GeoIpDatabase.CountryNameZh("MO"));

        // 城市与运营商粒度（NLG2 新增）
        Assert.True(db.TryResolve("223.5.5.5", out var ali, out var aliLocation));
        Assert.Equal("CN", ali);
        Assert.Contains("杭州", aliLocation, StringComparison.Ordinal);
        Assert.Contains("阿里", aliLocation, StringComparison.Ordinal);

        Assert.False(db.TryResolve("240.0.0.1", out _));
        Assert.False(db.TryResolve("192.0.2.1", out _));
        Assert.False(db.TryResolve("198.19.28.38", out _));
        Assert.False(db.TryResolve("::1", out _));
        Assert.False(db.TryResolve("not-an-ip", out _));

        Assert.All(db.CountryCodes, code =>
        {
            var name = GeoIpDatabase.CountryNameZh(code);
            Assert.False(string.IsNullOrWhiteSpace(name));
            if (code != "??")
            {
                Assert.NotEqual(code, name);
            }
        });
    }

    [Fact]
    public void GeoIpDatabase_ResourceFitsModuleBudget()
    {
        var assembly = typeof(GeoIpDatabase).Assembly;
        using var stream = assembly.GetManifestResourceStream("NetLens.Modules.Knowledge.geo.iptoasn-country-ipv4.geo");
        Assert.NotNull(stream);
        Assert.InRange(stream!.Length, 1024 * 1024, 4 * 1024 * 1024);
    }

    [Fact]
    public void GeoIpDatabase_TryParseIpv4_IsStrict()
    {
        Assert.True(GeoIpDatabase.TryParseIpv4("0.0.0.0", out var zero));
        Assert.Equal(0u, zero);
        Assert.True(GeoIpDatabase.TryParseIpv4("255.255.255.255", out var max));
        Assert.Equal(uint.MaxValue, max);
        Assert.True(GeoIpDatabase.TryParseIpv4("8.8.8.8", out var dns));
        Assert.Equal(0x08080808u, dns);

        foreach (var bad in new string?[] { null, string.Empty, "1.2.3", "1.2.3.4.5", "256.0.0.1", " 1.2.3.4", "1.2.3.4 ", "1.2.3.", "a.b.c.d", "::1" })
        {
            Assert.False(GeoIpDatabase.TryParseIpv4(bad, out _), $"应拒绝：{bad}");
        }
    }

    private static PacketRecord Packet(
        long id,
        ProtocolId top,
        ProtocolId app,
        byte[]? payload = null,
        FlowKey? flow = null,
        string[]? tags = null,
        ExpertInfo[]? experts = null)
    {
        PacketBuffer? buffer = null;
        if (payload is not null)
        {
            var pool = new PacketBufferPool();
            buffer = pool.Rent(payload, new RawPacket(payload));
        }

        return new PacketRecord
        {
            Id = id,
            Sequence = id,
            Buffer = buffer,
            FlowKey = flow,
            TopProtocol = top,
            AppProtocol = app,
            Tags = tags ?? [],
            Experts = experts ?? [],
            CapturedLength = payload?.Length ?? 0,
            OriginalLength = payload?.Length ?? 0,
            Direction = PacketDirection.Outbound,
            Verdict = PacketVerdict.Pass,
        };
    }

    private sealed class FakeSessionStore : ISessionStore
    {
        private readonly Dictionary<long, PacketRecord> _packets = [];

        public void Add(PacketRecord packet) => _packets[packet.Id] = packet;

        public ValueTask<PacketRecord?> GetPacketAsync(long packetId, CancellationToken ct) =>
            ValueTask.FromResult(_packets.TryGetValue(packetId, out var packet) ? packet : null);

        public ValueTask<long> CreateSessionAsync(string name, CaptureMode mode, CaptureSourceKind sourceKind, string? sourceFile, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask CompleteSessionAsync(long sessionId, long packetCount, long byteCount, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask<SessionInfo?> GetSessionAsync(long sessionId, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<SessionInfo>> ListSessionsAsync(CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask AppendPacketsAsync(long sessionId, IReadOnlyList<PacketRecord> packets, CancellationToken ct) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask<int> CountPacketsAsync(long sessionId, CancellationToken ct) =>
            throw new NotSupportedException();

        public ValueTask FlushAsync(CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class StubProvider(string id, string displayName, string version) : IKnowledgeProvider
    {
        public string Id => id;

        public string DisplayName => displayName;

        public string Version => version;

        public ValueTask<IReadOnlyList<KnowledgeArticle>> GetArticlesAsync(CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<KnowledgeArticle>>(
            [
                new KnowledgeArticle(
                    "plugin.acme.article",
                    "ACME 自定义协议",
                    "Custom",
                    "protocol",
                    [new KnowledgeSection("plugin.acme.article.overview", "概述", "acme-custom-token 是 ACME 私有协议的标识。", 1)],
                    ["acme", "custom"],
                    Source: string.Empty),
            ]);

        public ValueTask<IReadOnlyList<PacketTrait>> GetTraitsAsync(CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<PacketTrait>>(
            [
                new PacketTrait("trait.acme.custom", ProtocolId.Custom, TraitCategory.Application, "ACME 私有协议", "ACME 扩展特性", ["acme"], "plugin.acme.article"),
            ]);

        public ValueTask<IReadOnlyList<LearningPath>> GetLearningPathsAsync(CancellationToken ct = default) =>
            ValueTask.FromResult<IReadOnlyList<LearningPath>>(
            [
                new LearningPath(
                    "path.acme",
                    "ACME 入门",
                    "Custom",
                    "ACME 私有协议学习路径",
                    [new LearningStep("plugin.acme.article", "ACME 概览", "认识私有协议", [], ["抓一个 ACME 包"])],
                    "Intro"),
            ]);
    }
}
