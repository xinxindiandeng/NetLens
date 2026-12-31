namespace NetLens.UI;

using Avalonia.Controls;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 包详情独立窗口（协议树 + 字节视图）：主界面不再内嵌详情坞，统一由工具栏按钮与包行右键菜单打开。
/// 尺寸按原型二进制查看器模态（780×566）铺设；关闭按钮只隐藏窗口（保留选中包 / 滚动位置），
/// 主窗口关闭时才真正销毁，避免隐藏窗口阻止应用退出。
/// </summary>
internal sealed class PacketDetailWindow : Window
{
    private readonly MainWindow _owner;
    private readonly DetailDock _dock;
    private readonly Action? _onHidden;
    private bool _closing;

    /// <summary>构造包详情窗口。</summary>
    /// <param name="owner">主窗口（所有者：居中打开、随主窗口销毁）。</param>
    /// <param name="channel">详情坞渠道文案（网卡通道 / 会话库）。</param>
    /// <param name="loadHex">按包 ID 与字节来源读取字节。</param>
    /// <param name="loadNotes">按包 ID 与字节来源读取选区备注。</param>
    /// <param name="addNote">保存选区备注。</param>
    /// <param name="removeNote">删除选区备注。</param>
    /// <param name="onHidden">窗口被用户关闭（隐藏）后的回调：供页面同步「详情已关闭」状态。</param>
    public PacketDetailWindow(
        MainWindow owner,
        string channel,
        Func<long, ByteViewSource, int, Task<PacketHexDto?>> loadHex,
        Func<long, ByteViewSource, Task<IReadOnlyList<PacketNote>>> loadNotes,
        Func<NoteAnchor, string, Task<string?>> addNote,
        Func<PacketNote, Task<string?>> removeNote,
        Action? onHidden = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        _onHidden = onHidden;
        Title = "包详情";
        Width = 780;
        Height = 566;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.P.Bg;
        _dock = new DetailDock(owner, loadHex, loadNotes, addNote, removeNote);
        _dock.SetChannel(channel);
        Content = _dock.Root;
        owner.Closed += (_, _) =>
        {
            _closing = true;
            Close();
        };
    }

    /// <summary>窗口中当前展示的包（未选中为 <c>null</c>）。</summary>
    public PacketRowDto? Current => _dock.Current;

    /// <summary>切换到指定包（清空字节缓存与选区）。</summary>
    public void ShowPacket(PacketRowDto packet) => _dock.ShowPacket(packet);

    /// <summary>回到空态。</summary>
    public void ShowEmpty() => _dock.ShowEmpty();

    /// <summary>协议树读取失败时的占位文案。</summary>
    public void SetDetail(string text) => _dock.SetDetail(text);

    /// <summary>回填协议树与纯文本回退。</summary>
    public void SetDetail(PacketDetailDto? detail, string fallback) => _dock.SetDetail(detail, fallback);

    /// <summary>按「包 + 来源」增量刷新选区备注。</summary>
    public void RefreshNotes(NoteChanged change) => _dock.RefreshNotes(change);

    /// <summary>打开窗口并前置；<paramref name="hexMode"/> 决定落在字节视图还是协议树视图。</summary>
    /// <param name="hexMode">是否切到字节（十六进制）视图。</param>
    public void Open(bool hexMode)
    {
        if (!IsVisible)
        {
            if (!_owner.IsVisible)
            {
                // 主窗口尚未显示（启动阶段的状态回放）：不弹窗，等用户显式打开
                return;
            }

            Show(_owner);
        }

        Activate();
        if (hexMode)
        {
            _dock.ShowHex();
        }
        else
        {
            _dock.ShowTree();
        }
    }

    /// <summary>切到字节视图并为整包打开选区备注编辑器（包行菜单「添加备注…」）。</summary>
    public void OpenPacketNote() => _dock.OpenPacketNote();

    /// <inheritdoc />
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (_closing || e.Cancel)
        {
            return;
        }

        e.Cancel = true;
        Hide();
        _onHidden?.Invoke();
    }
}
