namespace NetLens.Services.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Classification;
using NetLens.Modules.Dissection;
using NetLens.Modules.Flows;

/// <summary>分类服务：按包 ID 重放解析并运行分类管线，产出分类结果、着色与风险专家信息（公开面仅 Kernel 类型）。</summary>
public sealed class ClassificationService
{
    private const int MaxPayloadSampleBytes = 16 * 1024;

    private readonly ISessionStore _store;
    private readonly DissectorPipeline _pipeline;
    private readonly ClassificationPipeline _classifier;
    private readonly ColorRuleEngine? _colors;

    /// <summary>构造分类服务。</summary>
    public ClassificationService(
        ISessionStore store,
        DissectorPipeline pipeline,
        ClassificationPipeline classifier,
        ColorRuleEngine? colors = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(classifier);
        _store = store;
        _pipeline = pipeline;
        _classifier = classifier;
        _colors = colors;
    }

    /// <summary>按包 ID 分类；包不存在抛 <see cref="NetLensException"/>（<c>classification.packet.not_found</c>）。</summary>
    public async Task<PacketClassification> ClassifyPacketAsync(long packetId, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "classification.invalid_packet", $"包 ID 非法：{packetId}。"));
        }

        var record = await _store.GetPacketAsync(packetId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "classification.packet.not_found", $"包不存在：{packetId}。"));
        if (record.Buffer is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "classification.packet.no_data", $"包 {packetId} 没有可用字节。"));
        }

        var dissection = _pipeline.Run(record.Buffer, record.Id);
        return await ClassifyAsync(record, dissection, ct).ConfigureAwait(false);
    }

    /// <summary>对已加载的包记录分类（可复用已有解析结果）。</summary>
    public async Task<PacketClassification> ClassifyAsync(PacketRecord record, DissectedPacket? dissection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var effective = dissection ?? (record.Buffer is null ? null : _pipeline.Run(record.Buffer, record.Id));
        var sample = ExtractPayloadSample(record, effective);
        var input = new ClassificationInput(record, effective, null, sample);
        var result = await _classifier.ClassifyAsync(input, ct).ConfigureAwait(false);
        var color = _colors?.Resolve(new FilterEvalContext(record, effective, null, result));
        var experts = BuildRiskExperts(result, record);
        return new PacketClassification(record, effective, result, color, experts);
    }

    private static ReadOnlyMemory<byte> ExtractPayloadSample(PacketRecord record, DissectedPacket? dissection)
    {
        if (record.Buffer is null || dissection is null)
        {
            return ReadOnlyMemory<byte>.Empty;
        }

        var frame = record.Buffer.Memory;
        var tcp = dissection.Layer("tcp");
        if (tcp is not null && TransportPayload.TryReadTcpSegment(tcp, frame, record.Timestamp, out var segment))
        {
            return Truncate(segment.Payload);
        }

        var udp = dissection.Layer("udp");
        return udp is null ? ReadOnlyMemory<byte>.Empty : Truncate(TransportPayload.ReadUdpPayload(udp, frame));
    }

    private static ReadOnlyMemory<byte> Truncate(ReadOnlyMemory<byte> payload) =>
        payload.Length <= MaxPayloadSampleBytes ? payload : payload[..MaxPayloadSampleBytes];

    private static IReadOnlyList<ExpertInfo> BuildRiskExperts(ClassificationResult result, PacketRecord record)
    {
        if (result.RiskTags.Count == 0)
        {
            return Array.Empty<ExpertInfo>();
        }

        var list = new List<ExpertInfo>(result.RiskTags.Count);
        foreach (var tag in result.RiskTags)
        {
            var (severity, summary, detail) = DescribeRisk(tag);
            list.Add(new ExpertInfo($"classification.{tag}", "classification", severity, summary, detail, record.Id, record.FlowId));
        }

        return list;
    }

    private static (ExpertSeverity Severity, string Summary, string? Detail) DescribeRisk(string tag) => tag switch
    {
        RiskTags.CleartextCredentials => (ExpertSeverity.Warn, "检测到明文凭据", "载荷中出现明文 Authorization 头或口令字段，建议改用 HTTPS/TLS。"),
        RiskTags.PrivateKeyMaterial => (ExpertSeverity.Error, "载荷包含私钥材料", "检测到 PEM 私钥标记，私钥不应在流量中明文传输。"),
        RiskTags.LegacyPlaintext => (ExpertSeverity.Note, "传统明文协议", "FTP/Telnet/SMTP/POP3/IMAP 等明文协议可能泄露凭据与内容。"),
        _ => (ExpertSeverity.Note, $"风险标签：{tag}", null),
    };
}
