namespace NetLens.UI;

/// <summary>分组导航条目（原型 <c>NIC_NAV</c> / <c>TXN_NAV</c> 的 <c>et-item</c>）。</summary>
/// <param name="View">视图键（packet / flow / stats / process / req / group / block）。</param>
/// <param name="Tab">分类键。</param>
/// <param name="Label">显示标签。</param>
internal sealed record NavItem(string View, string Tab, string Label)
{
    /// <summary>唯一键（视图 + 分类）。</summary>
    public string Key => $"{View}:{Tab}";
}

/// <summary>分组导航分组（原型 <c>et-group</c>：组标题 + 条目列表）。</summary>
/// <param name="Title">分组标题。</param>
/// <param name="Items">条目列表。</param>
internal sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

/// <summary>胶囊状态（顶栏会话按钮的状态胶囊）。</summary>
/// <param name="Text">文本。</param>
/// <param name="Warn">是否警告色（如「只读」「未选择」）。</param>
internal sealed record PillState(string Text, bool Warn = false);

/// <summary>键值对行（功能坞详情）。</summary>
/// <param name="Key">键。</param>
/// <param name="Value">值。</param>
internal sealed record KvRow(string Key, string Value);

/// <summary>分页页码按钮（数字页 / 省略号 / 上一页 / 下一页）。</summary>
/// <param name="Text">显示文本。</param>
/// <param name="Page">目标页码（从 1 开始；省略号为 0）。</param>
/// <param name="Active">是否当前页。</param>
/// <param name="Enabled">是否可点击。</param>
/// <param name="IsEllipsis">是否省略号占位。</param>
internal sealed record PageButtonItem(string Text, int Page, bool Active, bool Enabled, bool IsEllipsis = false);
