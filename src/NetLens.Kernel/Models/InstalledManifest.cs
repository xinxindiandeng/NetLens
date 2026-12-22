namespace NetLens.Kernel.Models;

/// <summary>已安装组件/文件清单（<c>installed.json</c>，局部 diff 基准；主文档 §19 辅助记录）。</summary>
/// <param name="SchemaVersion">清单 schema 版本。</param>
/// <param name="Version">当前安装的宿主版本。</param>
/// <param name="Components">已安装组件。</param>
/// <param name="Files">受管文件。</param>
/// <param name="UpdatedAt">更新时间。</param>
public sealed record InstalledManifest(
    int SchemaVersion,
    SemanticVersion Version,
    IReadOnlyList<InstalledComponent> Components,
    IReadOnlyList<InstalledFile> Files,
    DateTimeOffset UpdatedAt);
