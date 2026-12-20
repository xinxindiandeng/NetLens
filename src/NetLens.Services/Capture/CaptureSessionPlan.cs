namespace NetLens.Services.Capture;

using NetLens.Kernel.Models;

/// <summary>一次捕获/导入的执行计划（由应用层用例构造，服务层消费）。</summary>
/// <param name="Mode">抓包模式（文件导入 / 实时网卡等）。</param>
/// <param name="SourceKind">抓包源类型（决定从注册表解析哪个工厂）。</param>
/// <param name="Options">传递给抓包源的打开参数。</param>
/// <param name="SessionName">会话名称。</param>
/// <param name="SourceFile">离线源文件绝对路径（实时源为 <c>null</c>）。</param>
/// <param name="BatchMax">单批最大包数（达到即落库）。</param>
/// <param name="FlushInterval">按时间强制刷新未满批次的间隔（实时抓包用来降低落库延迟；<c>null</c> 表示仅按批大小）。</param>
/// <param name="AppScope">应用定向抓包范围；非空时在读取源外包一层用户态应用过滤并给包附带进程归属（<c>null</c> 表示不启用）。</param>
public sealed record CaptureSessionPlan(
    CaptureMode Mode,
    CaptureSourceKind SourceKind,
    CaptureOpenOptions Options,
    string SessionName,
    string? SourceFile = null,
    int BatchMax = 256,
    TimeSpan? FlushInterval = null,
    AppCaptureScope? AppScope = null);
