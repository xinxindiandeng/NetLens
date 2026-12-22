namespace NetLens.Kernel.Models;

/// <summary>规则作用平面。</summary>
public enum RuleScope
{
    /// <summary>应用平面（HTTP 请求/响应语义字段）。</summary>
    AppPlane,

    /// <summary>原始包平面（帧/载荷字节）。</summary>
    RawPlane,
}
