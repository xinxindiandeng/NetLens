namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>封包比对纯函数测试（LCS 差异、块合并、统一 diff 输出与隐藏相同行）。</summary>
public sealed class PacketDiffTests
{
    [Fact]
    public void Compare_IdenticalText_ReportsIdentical()
    {
        var result = PacketDiff.Compare("alpha\nbeta\ngamma", "alpha\nbeta\ngamma");

        Assert.True(result.Identical);
        Assert.Equal(0, result.Added);
        Assert.Equal(0, result.Removed);
        Assert.Equal(0, result.ChangedBlocks);
        Assert.Single(result.Blocks);
        Assert.Equal(PacketDiff.BlockKind.Equal, result.Blocks[0].Kind);
        Assert.Equal(3, result.Blocks[0].LeftCount);

        var unified = result.UnifiedText();
        Assert.StartsWith("--- 左\n+++ 右\n", unified, StringComparison.Ordinal);
        Assert.Contains("（两侧内容一致）", unified, StringComparison.Ordinal);
        Assert.Equal(unified, result.UnifiedText(hideEqual: true));
    }

    [Fact]
    public void Compare_NormalizesLineEndings_AndTreatsEmptyAsZeroLines()
    {
        var normalized = PacketDiff.Compare("a\r\nb\rc", "a\nb\nc");
        Assert.True(normalized.Identical);
        Assert.Equal(3, normalized.LeftLines.Count);

        var empty = PacketDiff.Compare(null, string.Empty);
        Assert.True(empty.Identical);
        Assert.Empty(empty.LeftLines);
        Assert.Empty(empty.Blocks);
        Assert.Contains("（两侧内容一致）", empty.UnifiedText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_ChangedLineInMiddle_ProducesSingleChangeBlock()
    {
        var result = PacketDiff.Compare("a\nb\nc", "a\nx\nc");

        Assert.False(result.Identical);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, result.Removed);
        Assert.Equal(1, result.ChangedBlocks);
        Assert.Collection(
            result.Blocks,
            block =>
            {
                Assert.Equal(PacketDiff.BlockKind.Equal, block.Kind);
                Assert.Equal((0, 1, 0, 1), (block.LeftStart, block.LeftCount, block.RightStart, block.RightCount));
            },
            block =>
            {
                Assert.Equal(PacketDiff.BlockKind.Change, block.Kind);
                Assert.Equal((1, 1, 1, 1), (block.LeftStart, block.LeftCount, block.RightStart, block.RightCount));
            },
            block =>
            {
                Assert.Equal(PacketDiff.BlockKind.Equal, block.Kind);
                Assert.Equal((2, 1, 2, 1), (block.LeftStart, block.LeftCount, block.RightStart, block.RightCount));
            });

        var unified = result.UnifiedText();
        Assert.Contains("  a\n@@ -2,1 +2,1 @@\n- b\n+ x\n  c\n", unified, StringComparison.Ordinal);

        var hidden = result.UnifiedText(hideEqual: true);
        Assert.DoesNotContain("  a\n", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("  c\n", hidden, StringComparison.Ordinal);
        Assert.Contains("- b\n+ x\n", hidden, StringComparison.Ordinal);
    }

    [Fact]
    public void Compare_AddedAndRemovedLines_CountCorrectly()
    {
        var added = PacketDiff.Compare("a\nb", "a\nb\nc");
        Assert.Equal(1, added.Added);
        Assert.Equal(0, added.Removed);
        Assert.Equal(1, added.ChangedBlocks);
        Assert.Contains("@@ -3,0 +3,1 @@\n+ c\n", added.UnifiedText(), StringComparison.Ordinal);

        var removed = PacketDiff.Compare("a\nb\nc", "a\nc");
        Assert.Equal(0, removed.Added);
        Assert.Equal(1, removed.Removed);
        Assert.Equal(1, removed.ChangedBlocks);
        Assert.Contains("@@ -2,1 +2,0 @@\n- b\n", removed.UnifiedText(), StringComparison.Ordinal);

        var fromEmpty = PacketDiff.Compare(string.Empty, "one\ntwo");
        Assert.Equal(2, fromEmpty.Added);
        Assert.Equal(0, fromEmpty.Removed);
        Assert.Equal(1, fromEmpty.ChangedBlocks);
    }

    [Fact]
    public void Compare_MultipleChangedBlocks_AreSeparatedByEqualBlocks()
    {
        var result = PacketDiff.Compare("a\nb\nc\nd\ne", "a\nX\nc\nY\ne");

        Assert.Equal(2, result.ChangedBlocks);
        Assert.Equal(2, result.Added);
        Assert.Equal(2, result.Removed);
        Assert.Equal(5, result.Blocks.Count);
        Assert.Equal(
            [PacketDiff.BlockKind.Equal, PacketDiff.BlockKind.Change, PacketDiff.BlockKind.Equal, PacketDiff.BlockKind.Change, PacketDiff.BlockKind.Equal],
            result.Blocks.Select(static block => block.Kind).ToArray());

        var hidden = result.UnifiedText(hideEqual: true);
        Assert.Contains("@@ -2,1 +2,1 @@\n- b\n+ X\n", hidden, StringComparison.Ordinal);
        Assert.Contains("@@ -4,1 +4,1 @@\n- d\n+ Y\n", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("  a\n", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("  c\n", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("  e\n", hidden, StringComparison.Ordinal);
    }
}
