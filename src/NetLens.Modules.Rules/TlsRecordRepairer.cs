namespace NetLens.Modules.Rules;

using System.Buffers.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// TLS 记录修复器（Order=90，主文档 §13.4.2）：原始平面加密载荷变长一律拒绝（<c>MOD.TLS_ENCRYPTED_RESIZE</c>）；
/// 应用平面已解密重加密（<see cref="RepairOptions.AllowTlsRecordResize"/>=true）时按 ≤<see cref="MaxRecordBytes"/>
/// 重写单条记录长度或分片为多条记录。定长替换放行。
/// </summary>
public sealed class TlsRecordRepairer : IProtocolRepairer
{
    /// <summary>构造 TLS 记录修复器。</summary>
    /// <param name="requireDecrypted">是否要求已解密（true 时仅 <see cref="RepairOptions.AllowTlsRecordResize"/> 放行变长）。</param>
    /// <param name="maxRecordBytes">单条 TLS 记录明文上限（默认 16384）。</param>
    public TlsRecordRepairer(bool requireDecrypted = true, int maxRecordBytes = 16384)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRecordBytes);

        RequireDecrypted = requireDecrypted;
        MaxRecordBytes = maxRecordBytes;
    }

    /// <inheritdoc />
    public string Id => "TlsRecordRepairer";

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Tls;

    /// <inheritdoc />
    public int Order => 90;

    /// <summary>是否要求已解密。</summary>
    public bool RequireDecrypted { get; }

    /// <summary>单条记录载荷上限。</summary>
    public int MaxRecordBytes { get; }

    /// <inheritdoc />
    public bool CanRepair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout))
        {
            return false;
        }

        var payload = layout.Payload(ctx.MutableFrame);
        return payload.Length >= 5 && (FrameLayout.IsTlsRecord(payload) || ctx.TopProtocol == ProtocolId.Tls);
    }

    /// <inheritdoc />
    public RepairResult Repair(in RepairContext ctx)
    {
        if (!FrameLayout.TryParse(ctx.MutableFrame, out var layout))
        {
            return RepairResult.Unchanged();
        }

        var payload = layout.Payload(ctx.MutableFrame);
        if (payload.Length < 5)
        {
            return RepairResult.Unchanged();
        }

        var delta = ctx.LengthDelta;
        if (delta == 0)
        {
            return RepairResult.Unchanged();
        }

        if (RequireDecrypted && !ctx.Options.AllowTlsRecordResize)
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Blocker,
                Id,
                "MOD.TLS_ENCRYPTED_RESIZE",
                $"原始平面 TLS 加密载荷不可变长（Δ={delta}），已拒绝。",
                "改用定长替换，或走应用平面（代理解密后重写并重加密，AllowTlsRecordResize=true）。");
        }

        if (!TryParseRecords(payload, out var records))
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Blocker,
                Id,
                "MOD.TLS_ENCRYPTED_RESIZE",
                "TLS 载荷不是完整的记录序列，无法重算记录长度。",
                "走应用平面由 TLS Codec 重新加密分片。");
        }

        if (records.Count != 1)
        {
            return RepairResult.Issue(
                ModificationIssueSeverity.Blocker,
                Id,
                "MOD.TLS_ENCRYPTED_RESIZE",
                $"多记录 TLS 载荷变长（Δ={delta}）不支持原始平面重分片。",
                "走应用平面由 TLS Codec 重新加密分片。");
        }

        var record = records[0];
        var body = payload[5..];
        var framed = new List<byte>(body.Length + 16);
        var offset = 0;
        do
        {
            var take = Math.Min(MaxRecordBytes, body.Length - offset);
            framed.Add(record.Type);
            framed.Add(record.Major);
            framed.Add(record.Minor);
            framed.Add((byte)(take >> 8));
            framed.Add((byte)(take & 0xFF));
            for (var i = 0; i < take; i++)
            {
                framed.Add(body[offset + i]);
            }

            offset += take;
        }
        while (offset < body.Length);

        var frame = new byte[layout.PayloadOffset + framed.Count];
        ctx.MutableFrame[..layout.PayloadOffset].CopyTo(frame);
        framed.CopyTo(frame, layout.PayloadOffset);
        return new RepairResult(frame, [], [Id]);
    }

    private static bool TryParseRecords(ReadOnlySpan<byte> payload, out List<TlsRecord> records)
    {
        records = [];
        var pos = 0;
        while (pos + 5 <= payload.Length)
        {
            var type = payload[pos];
            var major = payload[pos + 1];
            var minor = payload[pos + 2];
            var length = BinaryPrimitives.ReadUInt16BigEndian(payload[(pos + 3)..]);
            if (pos + 5 + length > payload.Length)
            {
                return false;
            }

            records.Add(new TlsRecord(type, major, minor, length));
            pos += 5 + length;
        }

        return pos == payload.Length && records.Count > 0;
    }

    private readonly record struct TlsRecord(byte Type, byte Major, byte Minor, int Length);
}
