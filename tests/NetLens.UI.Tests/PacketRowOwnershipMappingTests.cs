namespace NetLens.UI.Tests;

using NetLens.Application.Mapping;
using NetLens.Kernel.Models;
using Xunit;

/// <summary>F115：包列表行 DTO 携带随包归属（进程名 / PID / 归属质量键），供应用工作台按行展示。</summary>
public sealed class PacketRowOwnershipMappingTests
{
    [Fact]
    public void ToRow_MapsOwnership_ToProcessPidAndConfidenceKey()
    {
        var record = new PacketRecord
        {
            Id = 7,
            Sequence = 3,
            Timestamp = DateTimeOffset.UnixEpoch,
            CapturedLength = 54,
            OriginalLength = 54,
            Ownership = new PacketOwnership(
                "win:name:curl",
                "curl.exe",
                4904,
                @"C:\Windows\System32\curl.exe",
                AppAttributionSource.WindowsTcpTable,
                AttributionConfidence.High),
        };

        var row = DtoMapper.ToRow(record);

        Assert.Equal("curl.exe", row.ProcessName);
        Assert.Equal(4904, row.Pid);
        Assert.Equal("high", row.OwnerKey);
    }

    [Fact]
    public void ToRow_WithoutOwnership_LeavesOwnerFieldsNull()
    {
        var row = DtoMapper.ToRow(new PacketRecord { Id = 8, Sequence = 4 });

        Assert.Null(row.ProcessName);
        Assert.Null(row.Pid);
        Assert.Null(row.OwnerKey);
    }

    [Theory]
    [InlineData(AttributionConfidence.Exact, "exact")]
    [InlineData(AttributionConfidence.High, "high")]
    [InlineData(AttributionConfidence.Inferred, "inferred")]
    [InlineData(AttributionConfidence.Unknown, "unknown")]
    public void OwnerKeyOf_MapsAllConfidenceLevels(AttributionConfidence confidence, string expected)
    {
        Assert.Equal(expected, DtoMapper.OwnerKeyOf(confidence));
    }
}
