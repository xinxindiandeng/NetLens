namespace NetLens.UI;

/// <summary>列表行显示项：<see cref="Id"/> 为底层实体标识（会话/包），<see cref="Text"/> 为单行展示文本。</summary>
/// <param name="Id">实体标识（会话 ID 或包 ID）。</param>
/// <param name="Text">列表显示文本（由 ViewModel 派生）。</param>
public sealed record RowItem(long Id, string Text)
{
    /// <inheritdoc />
    public override string ToString() => Text;
}
