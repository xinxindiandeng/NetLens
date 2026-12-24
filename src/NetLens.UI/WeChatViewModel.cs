namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;

/// <summary>
/// 微信与小程序工作台视图模型（UI 规范 §32）：合规授权门控 → 包列表 → 导入 / 解包 / 源码文件查看 / 删除。
/// 只经应用层用例访问数据（§32.7：不直接访问 M23 模块或存储）；未确认授权前不读取、不展示任何包数据。
/// </summary>
public sealed class WeChatViewModel : ObservableObject
{
    /// <summary>读取包内文件的单次上限（与服务体系默认值一致）。</summary>
    public const int MaxFileReadBytes = 1024 * 1024;

    private readonly ManageWeChatConsentUseCase _consent;
    private readonly ListMiniProgramPackagesUseCase _list;
    private readonly ImportMiniProgramPackageUseCase _import;
    private readonly UnpackMiniProgramPackageUseCase _unpack;
    private readonly DeleteMiniProgramPackageUseCase _delete;
    private readonly ListMiniProgramFilesUseCase _listFiles;
    private readonly ReadMiniProgramFileUseCase _readFile;

    private bool _loaded;
    private bool _isConsentAccepted;
    private string _statusText = "微信与小程序模块已启用（M23）；使用前请确认合规授权。";
    private string _appIdInput = string.Empty;
    private MiniProgramPackageDto? _selectedPackage;
    private MiniProgramFileDto? _selectedFile;
    private string _fileContent = string.Empty;
    private bool _isFileBinary;
    private bool _isFileTruncated;

    /// <summary>构造微信工作台视图模型。</summary>
    public WeChatViewModel(
        ManageWeChatConsentUseCase consent,
        ListMiniProgramPackagesUseCase list,
        ImportMiniProgramPackageUseCase import,
        UnpackMiniProgramPackageUseCase unpack,
        DeleteMiniProgramPackageUseCase delete,
        ListMiniProgramFilesUseCase listFiles,
        ReadMiniProgramFileUseCase readFile)
    {
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(unpack);
        ArgumentNullException.ThrowIfNull(delete);
        ArgumentNullException.ThrowIfNull(listFiles);
        ArgumentNullException.ThrowIfNull(readFile);
        _consent = consent;
        _list = list;
        _import = import;
        _unpack = unpack;
        _delete = delete;
        _listFiles = listFiles;
        _readFile = readFile;
    }

    /// <summary>已导入的小程序包。</summary>
    public ObservableCollection<MiniProgramPackageDto> Packages { get; } = [];

    /// <summary>当前选中包的产物文件（仅已解包时加载）。</summary>
    public ObservableCollection<MiniProgramFileDto> Files { get; } = [];

    /// <summary>是否已确认合规授权（未授权时不渲染任何包/文件数据）。</summary>
    public bool IsConsentAccepted
    {
        get => _isConsentAccepted;
        private set
        {
            if (SetProperty(ref _isConsentAccepted, value))
            {
                OnPropertyChanged(nameof(NeedsConsent));
                OnPropertyChanged(nameof(CanManage));
                OnPropertyChanged(nameof(CanUnpackSelected));
            }
        }
    }

    /// <summary>是否需要显示授权确认页（与 <see cref="IsConsentAccepted"/> 相反）。</summary>
    public bool NeedsConsent => !IsConsentAccepted;

    /// <summary>授权后是否可进行包管理操作。</summary>
    public bool CanManage => IsConsentAccepted;

    /// <summary>底部状态文本（含成功摘要、失败原因与错误码）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>解包时可选的 appid 输入（<c>V1MMWX</c> 加密包缺 appid 时手动填写）。</summary>
    public string AppIdInput
    {
        get => _appIdInput;
        set => SetProperty(ref _appIdInput, value ?? string.Empty);
    }

    /// <summary>当前选中的包（空态为 <c>null</c>）。</summary>
    public MiniProgramPackageDto? SelectedPackage
    {
        get => _selectedPackage;
        private set
        {
            if (SetProperty(ref _selectedPackage, value))
            {
                OnPropertyChanged(nameof(HasSelectedPackage));
                OnPropertyChanged(nameof(CanUnpackSelected));
            }
        }
    }

    /// <summary>是否选中了包。</summary>
    public bool HasSelectedPackage => SelectedPackage is not null;

    /// <summary>是否可以解包当前选中的包。</summary>
    public bool CanUnpackSelected => IsConsentAccepted && SelectedPackage is not null;

    /// <summary>当前选中的产物文件。</summary>
    public MiniProgramFileDto? SelectedFile
    {
        get => _selectedFile;
        private set => SetProperty(ref _selectedFile, value);
    }

    /// <summary>当前文件的文本内容（二进制时为空串）。</summary>
    public string FileContent
    {
        get => _fileContent;
        private set
        {
            if (SetProperty(ref _fileContent, value))
            {
                OnPropertyChanged(nameof(FilePreviewText));
            }
        }
    }

    /// <summary>当前文件是否为二进制（非合法 UTF-8）。</summary>
    public bool IsFileBinary
    {
        get => _isFileBinary;
        private set
        {
            if (SetProperty(ref _isFileBinary, value))
            {
                OnPropertyChanged(nameof(IsTextFile));
                OnPropertyChanged(nameof(FilePreviewText));
            }
        }
    }

    /// <summary>当前文件是否因读取上限被截断。</summary>
    public bool IsFileTruncated
    {
        get => _isFileTruncated;
        private set => SetProperty(ref _isFileTruncated, value);
    }

    /// <summary>是否可按文本展示当前文件。</summary>
    public bool IsTextFile => !IsFileBinary;

    /// <summary>预览区展示文本：二进制文件显示占位说明，文本文件显示原文。</summary>
    public string FilePreviewText => IsFileBinary
        ? SelectedFile is { } file ? $"二进制文件（{file.Size} 字节），暂不按文本展示。" : string.Empty
        : FileContent;

    /// <summary>首次进入页面加载（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task LoadAsync(CancellationToken ct = default)
    {
        _loaded = true;
        return RefreshAsync(ct);
    }

    /// <summary>页面显示时触发：未加载过则加载一次。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task ActivateAsync(CancellationToken ct = default) => _loaded ? Task.CompletedTask : LoadAsync(ct);

    /// <summary>重新读取授权状态与包列表（「刷新」按钮与 F5）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            var consent = await _consent.GetStatusAsync(ct).ConfigureAwait(true);
            if (!consent.IsSuccess || consent.Value is null)
            {
                StatusText = $"失败：读取授权状态：{FormatError(consent.Error)}";
                return;
            }

            IsConsentAccepted = consent.Value.Accepted;
            if (!IsConsentAccepted)
            {
                ClearData();
                StatusText = "未授权：请先阅读并同意合规确认（仅处理本人或已授权目标）。";
                return;
            }

            await LoadPackagesAsync(SelectedPackage?.Id, updateStatus: true, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载微信工作台异常：{ex.Message}";
        }
    }

    /// <summary>确认合规授权并加载包列表（「同意并继续」）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> AcceptConsentAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _consent.AcceptAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：确认授权：{FormatError(result.Error)}";
                return false;
            }

            await RefreshAsync(ct).ConfigureAwait(true);
            if (IsConsentAccepted)
            {
                StatusText = "已确认授权：仅处理本人设备/账号或已获授权的包（本地处理，只读解包，不重打包）。";
            }

            return IsConsentAccepted;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：确认授权异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>撤回授权并清空已加载数据（「撤回授权」）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> RevokeConsentAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _consent.RevokeAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：撤回授权：{FormatError(result.Error)}";
                return false;
            }

            IsConsentAccepted = false;
            ClearData();
            StatusText = "已撤回授权：不再读取或展示任何小程序包数据。";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：撤回授权异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>导入小程序包（只探测格式，不解包；失败返回 <c>null</c> 并在状态栏给出 <c>WX-*</c> 原因）。</summary>
    /// <param name="path">包文件路径。</param>
    /// <param name="appId">可选 appid。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramPackageDto?> ImportAsync(string path, string? appId, CancellationToken ct = default)
    {
        try
        {
            var result = await _import.ExecuteAsync(path, string.IsNullOrWhiteSpace(appId) ? null : appId.Trim(), ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：导入包：{FormatError(result.Error)}";
                return null;
            }

            var package = result.Value;
            for (var i = Packages.Count - 1; i >= 0; i--)
            {
                if (string.Equals(Packages[i].Id, package.Id, StringComparison.Ordinal))
                {
                    Packages.RemoveAt(i);
                }
            }

            Packages.Insert(0, package);
            SelectedPackage = package;
            ClearFiles();
            AppIdInput = package.AppId ?? string.Empty;
            StatusText = $"已导入：{package.DisplayName}（{package.Format}，{package.Status}）";
            return package;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：导入包异常：{ex.Message}";
            return null;
        }
    }

    /// <summary>选中包并加载其产物文件（未解包包不加载文件）。（包列表点选）</summary>
    /// <param name="package">目标包。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SelectPackageAsync(MiniProgramPackageDto? package, CancellationToken ct = default)
    {
        SelectedPackage = package;
        ClearFiles();
        if (package is null)
        {
            return;
        }

        AppIdInput = package.AppId ?? string.Empty;
        if (string.Equals(package.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal))
        {
            await LoadFilesAsync(package, ct).ConfigureAwait(true);
        }
    }

    /// <summary>解包当前选中的包（缺省使用导入时登记的 appid 或 <see cref="AppIdInput"/>）。</summary>
    /// <param name="overwrite">产物目录已存在时是否覆盖。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> UnpackSelectedAsync(bool overwrite, CancellationToken ct = default)
    {
        if (SelectedPackage is not { } package)
        {
            StatusText = "失败：请先选择要解包的小程序包。";
            return false;
        }

        try
        {
            var appId = string.IsNullOrWhiteSpace(AppIdInput) ? package.AppId : AppIdInput.Trim();
            var result = await _unpack.ExecuteAsync(package.Id, appId, overwrite, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                var failure = $"失败：解包 {package.DisplayName}：{FormatError(result.Error)}";
                await LoadPackagesAsync(package.Id, updateStatus: false, ct).ConfigureAwait(true);
                StatusText = failure;
                return false;
            }

            var unpacked = result.Value;
            var summary = $"已解包：{unpacked.FileCount} 个文件（{unpacked.TotalBytes} 字节，已解密：{(unpacked.Decrypted ? "是" : "否")}）";
            await LoadPackagesAsync(package.Id, updateStatus: false, ct).ConfigureAwait(true);
            StatusText = summary;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：解包异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>删除当前选中的包与产物（不可恢复）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> DeleteSelectedAsync(CancellationToken ct = default)
    {
        if (SelectedPackage is not { } package)
        {
            StatusText = "失败：请先选择要删除的小程序包。";
            return false;
        }

        try
        {
            var result = await _delete.ExecuteAsync(package.Id, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = $"失败：删除 {package.DisplayName}：{FormatError(result.Error)}";
                return false;
            }

            Packages.Remove(package);
            ClearFiles();
            var next = Packages.FirstOrDefault();
            SelectedPackage = next;
            if (next is not null)
            {
                AppIdInput = next.AppId ?? string.Empty;
                if (string.Equals(next.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal))
                {
                    await LoadFilesAsync(next, ct).ConfigureAwait(true);
                }
            }

            StatusText = $"已删除：{package.DisplayName}";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：删除异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>打开产物文件并加载内容预览（只读）。</summary>
    /// <param name="file">文件条目。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> OpenFileAsync(MiniProgramFileDto file, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (SelectedPackage is not { } package)
        {
            StatusText = "失败：请先选择小程序包。";
            return false;
        }

        SelectedFile = file;
        try
        {
            var result = await _readFile.ExecuteAsync(package.Id, file.Path, MaxFileReadBytes, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                FileContent = string.Empty;
                IsFileBinary = false;
                IsFileTruncated = false;
                StatusText = $"失败：读取文件 {file.Path}：{FormatError(result.Error)}";
                return false;
            }

            var content = result.Value;
            IsFileBinary = !content.IsText;
            IsFileTruncated = content.Truncated;
            FileContent = content.IsText ? content.Text : string.Empty;
            StatusText = content.IsText
                ? $"已打开：{content.Path}（{content.SizeBytes} 字节{(content.Truncated ? "，已截断" : string.Empty)}）"
                : $"二进制文件：{content.Path}（{content.SizeBytes} 字节）";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取文件异常：{ex.Message}";
            return false;
        }
    }

    private async Task LoadPackagesAsync(string? selectedId, bool updateStatus, CancellationToken ct)
    {
        var result = await _list.ExecuteAsync(ct).ConfigureAwait(true);
        if (!result.IsSuccess || result.Value is null)
        {
            if (updateStatus)
            {
                StatusText = $"失败：读取小程序包：{FormatError(result.Error)}";
            }

            return;
        }

        var items = result.Value;
        Packages.Clear();
        foreach (var item in items)
        {
            Packages.Add(item);
        }

        MiniProgramPackageDto? selected = null;
        if (selectedId is not null)
        {
            foreach (var item in items)
            {
                if (string.Equals(item.Id, selectedId, StringComparison.Ordinal))
                {
                    selected = item;
                    break;
                }
            }
        }

        if (selected is null && items.Count > 0)
        {
            selected = items[0];
        }

        SelectedPackage = selected;
        ClearFiles();
        if (selected is not null)
        {
            AppIdInput = selected.AppId ?? string.Empty;
            if (string.Equals(selected.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal))
            {
                await LoadFilesAsync(selected, ct).ConfigureAwait(true);
            }
        }

        if (updateStatus)
        {
            var unpacked = items.Count(item => string.Equals(item.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal));
            StatusText = items.Count == 0
                ? "已授权 · 尚无小程序包，可点击「导入…」选择 wxapkg / V1MMWX 包文件。"
                : $"已授权 · 共 {items.Count} 个包（已解包 {unpacked} 个）";
        }
    }

    private async Task LoadFilesAsync(MiniProgramPackageDto package, CancellationToken ct)
    {
        var result = await _listFiles.ExecuteAsync(package.Id, ct).ConfigureAwait(true);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusText = $"失败：读取产物清单：{FormatError(result.Error)}";
            return;
        }

        foreach (var file in result.Value)
        {
            Files.Add(file);
        }
    }

    private void ClearFiles()
    {
        Files.Clear();
        SelectedFile = null;
        FileContent = string.Empty;
        IsFileBinary = false;
        IsFileTruncated = false;
    }

    private void ClearData()
    {
        Packages.Clear();
        SelectedPackage = null;
        AppIdInput = string.Empty;
        ClearFiles();
    }

    private static string FormatError(ErrorInfo? error) =>
        error is null ? "未知错误" : $"{error.Message}（{error.Code}）";
}
