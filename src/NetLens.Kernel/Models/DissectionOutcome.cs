namespace NetLens.Kernel.Models;

/// <summary>解析结果分类：完整解析 / 部分解析 / 未知协议 / 畸形。</summary>
public enum DissectionOutcome
{
    Complete,
    Partial,
    Unknown,
    Malformed,
}
