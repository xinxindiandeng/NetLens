namespace NetLens.Services.Processing;

/// <summary>处理管线运行指标（计数守恒：入 = 入库 + 丢弃）。</summary>
public sealed record PipelineMetrics(
    long PacketsIngested,
    long BytesIngested,
    long Batches,
    long Dropped,
    long DissectionErrors);
