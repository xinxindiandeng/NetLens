namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>重放重发请求（<see cref="ModificationChannel.ReplayResend"/> 通道输入；主文档 §13.5.1）。</summary>
/// <param name="Request">待重放的 HTTP 请求（可为语义编辑后的请求）。</param>
/// <param name="TargetEndpoint">目标端点（可空；为空时按请求 Host 解析，仅支持明文 http）。</param>
/// <param name="Options">重放选项（可空；默认单次发送、不失败即停）。</param>
public sealed record ReplayResendRequest(
    HttpRequestData Request,
    Endpoint? TargetEndpoint = null,
    ReplayOptions? Options = null);

/// <summary>重放重发结果。</summary>
/// <param name="IsSuccess">是否发送成功。</param>
/// <param name="Summary">重放汇总（目标数固定为 1；失败原因写入 <see cref="ReplaySummary.Warning"/>）。</param>
/// <param name="Send">发送回执（可空）。</param>
/// <param name="Target">实际发送目标端点（可空）。</param>
/// <param name="Error">失败错误（成功为 <c>null</c>）。</param>
/// <param name="Response">读到的 HTTP 响应（可空 = 对端未回包或响应无法解析；F255 响应查看）。</param>
public sealed record ReplayResendResult(
    bool IsSuccess,
    ReplaySummary? Summary,
    SendResult? Send,
    Endpoint? Target = null,
    ErrorInfo? Error = null,
    ReplayHttpResponse? Response = null);

/// <summary>重放时读到的 HTTP 响应快照（仅明文 HTTP/1.x，正文按上限截断）。</summary>
/// <param name="StatusCode">状态码。</param>
/// <param name="ReasonPhrase">原因短语（可空）。</param>
/// <param name="Headers">响应头。</param>
/// <param name="BodyBytes">实际收到的正文字节数（可能因截断小于声明长度）。</param>
/// <param name="BodyPreview">正文预览（文本按 UTF-8，二进制按十六进制；无正文为 <c>null</c>）。</param>
/// <param name="Truncated">正文是否按上限截断。</param>
public sealed record ReplayHttpResponse(
    int StatusCode,
    string? ReasonPhrase,
    HttpHeaders Headers,
    int BodyBytes,
    string? BodyPreview,
    bool Truncated);
