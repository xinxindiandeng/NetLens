namespace NetLens.Kernel.Models;

/// <summary>流内方向：相对流中首个被观察到的包（通常为客户端 → 服务端）。</summary>
public enum FlowDirection
{
    /// <summary>未知。</summary>
    Unknown,

    /// <summary>与流首包同向（正向）。</summary>
    Forward,

    /// <summary>与流首包反向（逆向）。</summary>
    Reverse,
}
