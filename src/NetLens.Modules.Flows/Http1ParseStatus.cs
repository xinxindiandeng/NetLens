namespace NetLens.Modules.Flows;

/// <summary>HTTP/1.x 单条消息解析状态。</summary>
public enum Http1ParseStatus
{
    /// <summary>数据不足，需要继续等待后续字节。</summary>
    Incomplete,

    /// <summary>已完整解析一条消息。</summary>
    Complete,

    /// <summary>报文格式非法或超出上限。</summary>
    Error,
}
