namespace NetLens.Kernel.Contracts;

/// <summary>分类器契约（按 <see cref="Order"/> 升序执行；异常由管线隔离）。</summary>
public interface IClassifier
{
    /// <summary>分类器标识（用于证据与日志）。</summary>
    string Id { get; }

    /// <summary>执行顺序（升序，越小越先执行）。</summary>
    int Order { get; }

    /// <summary>对一个包给出分类贡献；无贡献返回 <see cref="ClassificationContribution.None"/>。</summary>
    ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct);
}
