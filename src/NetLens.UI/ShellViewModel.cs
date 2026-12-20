namespace NetLens.UI;

using System.ComponentModel;

/// <summary>外壳视图模型：三个页签（实时抓包 / 会话与包 / 工具箱）+ 统一状态栏文本。</summary>
public sealed class ShellViewModel : ObservableObject
{
    private int _selectedTabIndex;

    /// <summary>构造外壳视图模型。</summary>
    public ShellViewModel(CaptureViewModel capture, MainViewModel library, ToolboxViewModel toolbox)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(toolbox);
        Capture = capture;
        Library = library;
        Toolbox = toolbox;
        Capture.PropertyChanged += OnChildChanged;
        Library.PropertyChanged += OnChildChanged;
        Toolbox.PropertyChanged += OnChildChanged;
    }

    /// <summary>实时抓包页。</summary>
    public CaptureViewModel Capture { get; }

    /// <summary>会话与包（资料库）页。</summary>
    public MainViewModel Library { get; }

    /// <summary>协议工具箱页。</summary>
    public ToolboxViewModel Toolbox { get; }

    /// <summary>当前页签序号。</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>状态栏文本（跟随当前页签）。</summary>
    public string StatusText => SelectedTabIndex switch
    {
        0 => Capture.StatusText,
        1 => Library.StatusText,
        _ => Toolbox.StatusText,
    };

    /// <summary>初始化三页数据；任一页失败只影响自己的状态文本，不影响其它页。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await Capture.LoadAsync(ct).ConfigureAwait(true);
        await Library.RefreshAsync(ct).ConfigureAwait(true);
        await Toolbox.LoadAsync(ct).ConfigureAwait(true);
    }

    private void OnChildChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.StatusText) or nameof(MainViewModel.StatusText) or nameof(ToolboxViewModel.StatusText))
        {
            OnPropertyChanged(nameof(StatusText));
        }
    }
}
