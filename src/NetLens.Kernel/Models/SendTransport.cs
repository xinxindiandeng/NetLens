namespace NetLens.Kernel.Models;

/// <summary>原始包/重放发送使用的传输方式。</summary>
public enum SendTransport
{
    /// <summary>UDP 数据报（本机任意源端口）。</summary>
    Udp,

    /// <summary>TCP 连接发送（连接目标后写入载荷并关闭）。</summary>
    Tcp,

    /// <summary>原始帧注入（需驱动/特权后端，最小发送器未实现）。</summary>
    Raw,
}
