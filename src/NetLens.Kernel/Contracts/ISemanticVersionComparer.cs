namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>版本比较策略（渠道/跳过/固定/降级规则；主文档 §3.8.2）。</summary>
public interface ISemanticVersionComparer
{
    /// <summary>比较两个版本。</summary>
    /// <param name="a">版本 A。</param>
    /// <param name="b">版本 B。</param>
    int Compare(SemanticVersion a, SemanticVersion b);

    /// <summary>判断候选发布按当前设置和当前版本是否可接受。</summary>
    /// <param name="candidate">候选发布。</param>
    /// <param name="settings">更新设置。</param>
    /// <param name="current">当前版本。</param>
    bool IsAcceptable(ReleaseInfo candidate, UpdateSettings settings, SemanticVersion current);
}
