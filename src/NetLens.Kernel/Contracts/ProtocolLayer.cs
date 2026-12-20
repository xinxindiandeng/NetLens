namespace NetLens.Kernel.Contracts;

/// <summary>解析器所在协议层（决定管线挂接位置与优先级）。</summary>
public enum ProtocolLayer
{
    Link,
    Network,
    Transport,
    Application,
    Malformed,
}
