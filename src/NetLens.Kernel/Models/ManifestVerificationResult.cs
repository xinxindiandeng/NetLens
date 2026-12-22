namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>清单/包校验结果（主文档 §3.8.1）。</summary>
/// <param name="IsSuccess">是否通过。</param>
/// <param name="KeyId">签名密钥 ID（可空）。</param>
/// <param name="Error">错误（成功时为 <c>null</c>）。</param>
/// <param name="FailedFiles">校验失败文件。</param>
public sealed record ManifestVerificationResult(
    bool IsSuccess,
    string? KeyId,
    ErrorInfo? Error,
    IReadOnlyList<string> FailedFiles);
