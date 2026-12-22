namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>回抓候选匹配算法契约（实现位于 <c>Modules.Rules</c>）。</summary>
public interface ILineageMatcher
{
    /// <summary>计算候选对某期望的匹配得分。</summary>
    /// <param name="expectation">回抓期望。</param>
    /// <param name="candidate">回抓候选。</param>
    /// <param name="signals">产出的信号列表。</param>
    double Score(RecaptureExpectation expectation, RecaptureCandidate candidate, out IReadOnlyList<RecaptureSignal> signals);

    /// <summary>在一组候选中选出最优匹配；全部低于阈值返回 <c>null</c>。</summary>
    /// <param name="expectation">回抓期望。</param>
    /// <param name="candidates">候选列表。</param>
    RecaptureMatch? Match(RecaptureExpectation expectation, IReadOnlyList<RecaptureCandidate> candidates);
}
