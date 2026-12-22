namespace NetLens.Kernel.Models;

/// <summary>媒体轨道类型（主文档 §3.6.4 / §17）。</summary>
public enum MediaKind
{
    /// <summary>音频。</summary>
    Audio,

    /// <summary>视频。</summary>
    Video,

    /// <summary>应用数据（DataChannel/SCTP）。</summary>
    Application,
}
