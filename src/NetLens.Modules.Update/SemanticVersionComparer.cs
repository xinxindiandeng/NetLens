namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>版本比较与候选可接受性判定（渠道/跳过/固定/预发布；主文档 §3.8.2 最小实现）。</summary>
public sealed class SemanticVersionComparer : ISemanticVersionComparer
{
    /// <inheritdoc />
    public int Compare(SemanticVersion a, SemanticVersion b) => a.CompareTo(b);

    /// <inheritdoc />
    public bool IsAcceptable(ReleaseInfo candidate, UpdateSettings settings, SemanticVersion current)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(settings);
        if (candidate.Version <= current)
        {
            return false;
        }

        if ((int)candidate.Channel > (int)settings.Channel)
        {
            return false;
        }

        if (candidate.IsPrerelease && settings.Channel == ReleaseChannel.Stable)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(settings.PinnedVersion)
            && !string.Equals(candidate.Version.ToString(), settings.PinnedVersion.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(settings.SkippedVersion)
            && string.Equals(candidate.Version.ToString(), settings.SkippedVersion.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }
}
