namespace NetLens.Classification.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Classification;
using Xunit;

public sealed class ClassifierTests
{
    [Fact]
    public async Task ProtocolClassifier_MapsHttpDnsArpAndTransport()
    {
        var classifier = new ProtocolClassifier();
        var http = await classifier.ClassifyAsync(ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1)), CancellationToken.None);
        Assert.Equal(ClassificationCategories.Web, http.Category);
        Assert.Equal(0.9, http.Confidence, 3);
        Assert.Contains("Http1", http.Evidence);

        var dns = await classifier.ClassifyAsync(ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Dns, transport: ProtocolId.Udp)), CancellationToken.None);
        Assert.Equal(ClassificationCategories.Dns, dns.Category);

        var arp = await classifier.ClassifyAsync(ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Arp, ProtocolId.Unknown)), CancellationToken.None);
        Assert.Equal(ClassificationCategories.NetworkControl, arp.Category);

        var tcp = await classifier.ClassifyAsync(ClassificationFixture.Input(ClassificationFixture.Packet(ProtocolId.Tcp, ProtocolId.Unknown)), CancellationToken.None);
        Assert.Equal(ClassificationCategories.Transport, tcp.Category);
    }

    [Fact]
    public async Task ContentTypeClassifier_PrefersHeaderThenSniffsMagic()
    {
        var classifier = new ContentTypeClassifier();
        var httpPacket = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1);
        var dissection = ClassificationFixture.Dissection(ProtocolId.Http1, ClassificationFixture.HttpNode("text/html; charset=utf-8"));
        var fromHeader = await classifier.ClassifyAsync(ClassificationFixture.Input(httpPacket, "GET / HTTP/1.1\r\n\r\n", dissection), CancellationToken.None);
        Assert.Equal("text/html", fromHeader.ContentType);
        Assert.Equal(0.95, fromHeader.Confidence, 3);

        var plain = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Unknown, transport: ProtocolId.Udp);
        var gzip = await classifier.ClassifyAsync(ClassificationFixture.Input(plain, [0x1F, 0x8B, 0x08, 0x00]), CancellationToken.None);
        Assert.Equal("application/gzip", gzip.ContentType);

        var json = await classifier.ClassifyAsync(ClassificationFixture.Input(plain, "{\"a\":1}"), CancellationToken.None);
        Assert.Equal("application/json", json.ContentType);

        var empty = await classifier.ClassifyAsync(ClassificationFixture.Input(plain), CancellationToken.None);
        Assert.Null(empty.ContentType);
        Assert.Null(empty.Evidence);
    }

    [Fact]
    public async Task SecurityRiskClassifier_DetectsCredentialsPrivateKeyAndLegacyPorts()
    {
        var classifier = new SecurityRiskClassifier();
        var http = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Http1);
        var auth = await classifier.ClassifyAsync(
            ClassificationFixture.Input(http, "GET /secret HTTP/1.1\r\nAuthorization: Basic dXNlcjpwYXNz\r\n\r\n"),
            CancellationToken.None);
        Assert.Equal(RiskLevel.High, auth.Risk);
        Assert.Contains(RiskTags.CleartextCredentials, auth.RiskTags!);

        var key = await classifier.ClassifyAsync(
            ClassificationFixture.Input(http, "-----BEGIN RSA PRIVATE KEY-----\r\nMIIE..."),
            CancellationToken.None);
        Assert.Equal(RiskLevel.Critical, key.Risk);
        Assert.Contains(RiskTags.PrivateKeyMaterial, key.RiskTags!);

        var telnet = ClassificationFixture.Packet(ProtocolId.Ethernet, ProtocolId.Unknown, dstPort: 23);
        var legacy = await classifier.ClassifyAsync(ClassificationFixture.Input(telnet, "login:"), CancellationToken.None);
        Assert.Equal(RiskLevel.Medium, legacy.Risk);
        Assert.Contains(RiskTags.LegacyPlaintext, legacy.RiskTags!);

        var clean = await classifier.ClassifyAsync(
            ClassificationFixture.Input(http, "GET / HTTP/1.1\r\nHost: example.com\r\n\r\n"),
            CancellationToken.None);
        Assert.Null(clean.Risk);
        Assert.Null(clean.RiskTags);
    }
}
