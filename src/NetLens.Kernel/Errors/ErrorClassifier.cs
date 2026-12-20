namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Primitives;

/// <summary>异常 → <see cref="ErrorInfo"/> 的统一映射（主文档 §11.2）。</summary>
public static class ErrorClassifier
{
    /// <summary>把异常映射为结构化错误，区分取消与超时。</summary>
    public static ErrorInfo Classify(Exception exception, string moduleId, string? operation, bool cancellationRequested)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var code = string.IsNullOrEmpty(operation) ? $"{moduleId}.error" : $"{moduleId}.{operation}";
        return exception switch
        {
            NetLensException nl => nl.Error,
            OperationCanceledException when cancellationRequested =>
                new ErrorInfo(ErrorKind.Cancelled, code, "操作已取消。", Retryable: false),
            OperationCanceledException or TimeoutException =>
                new ErrorInfo(ErrorKind.Timeout, code, "操作超时。", Retryable: true),
            UnauthorizedAccessException =>
                new ErrorInfo(ErrorKind.Permission, code, "权限不足。", Hint: "请以管理员身份运行或授予所需权限。", Retryable: false),
            IOException or System.Net.Sockets.SocketException or System.Net.Http.HttpRequestException =>
                new ErrorInfo(ErrorKind.Network, code, "网络或 I/O 错误。", Retryable: true),
            FormatException or ArgumentException =>
                new ErrorInfo(ErrorKind.Validation, code, "输入格式不正确。", Retryable: false),
            PlatformNotSupportedException or DllNotFoundException or NotSupportedException =>
                new ErrorInfo(ErrorKind.Unsupported, code, "当前平台或宿主不支持该能力。", Retryable: false),
            System.Text.Json.JsonException =>
                new ErrorInfo(ErrorKind.Validation, code, "JSON 格式不正确。", Retryable: false),
            _ => new ErrorInfo(ErrorKind.Internal, code, "内部错误。", Retryable: false),
        };
    }
}
