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
    private readonly ReadDecodedMiniProgramFileUseCase _readDecoded;
    private readonly ScanMiniProgramRisksUseCase _scanRisks;
    private readonly ApplyMiniProgramRetentionUseCase _retention;
    private readonly DiscoverMiniProgramSourcesUseCase _discoverSources;
    private readonly FindMiniProgramTrafficUseCase _findTraffic;

    private bool _loaded;
    private bool _isConsentAccepted;
    private string _statusText = "微信与小程序模块已启用（M23）；使用前请确认合规授权。";
    private string _appIdInput = string.Empty;
    private MiniProgramPackageDto? _selectedPackage;
    private MiniProgramFileDto? _selectedFile;
    private string _fileContent = string.Empty;
    private bool _isFileBinary;
    private bool _isFileTruncated;
    private bool _isBeautified;
    private string _previewNotice = string.Empty;

    /// <summary>构造微信工作台视图模型。</summary>
    public WeChatViewModel(
        ManageWeChatConsentUseCase consent,
        ListMiniProgramPackagesUseCase list,
        ImportMiniProgramPackageUseCase import,
        UnpackMiniProgramPackageUseCase unpack,
        DeleteMiniProgramPackageUseCase delete,
        ListMiniProgramFilesUseCase listFiles,
        ReadMiniProgramFileUseCase readFile,
        ReadDecodedMiniProgramFileUseCase readDecoded,
        ScanMiniProgramRisksUseCase scanRisks,
        ApplyMiniProgramRetentionUseCase retention,
        DiscoverMiniProgramSourcesUseCase discoverSources,
        FindMiniProgramTrafficUseCase findTraffic)
    {
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(unpack);
        ArgumentNullException.ThrowIfNull(delete);
        ArgumentNullException.ThrowIfNull(listFiles);
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(readDecoded);
        ArgumentNullException.ThrowIfNull(scanRisks);
        ArgumentNullException.ThrowIfNull(retention);
        ArgumentNullException.ThrowIfNull(discoverSources);
        ArgumentNullException.ThrowIfNull(findTraffic);
        _consent = consent;
        _list = list;
        _import = import;
        _unpack = unpack;
        _delete = delete;
        _listFiles = listFiles;
        _readFile = readFile;
        _readDecoded = readDecoded;
        _scanRisks = scanRisks;
        _retention = retention;
        _discoverSources = discoverSources;
        _findTraffic = findTraffic;
    }

    /// <summary>已导入的小程序包。</summary>
    public ObservableCollection<MiniProgramPackageDto> Packages { get; } = [];

    /// <summary>本机发现的小程序包候选（仅「扫描本机」后填充）。</summary>
    public ObservableCollection<MiniProgramSourceDto> Sources { get; } = [];

    /// <summary>当前选中包的产物文件（仅已解包时加载）。</summary>
    public ObservableCollection<MiniProgramFileDto> Files { get; } = [];

    /// <summary>当前选中包的静态风险命中（仅「风险扫描」后填充）。</summary>
    public ObservableCollection<MiniProgramRiskDto> Risks { get; } = [];

    /// <summary>归属到小程序抓包流量（仅「关联流量」后填充；来源是 Referer 中的 appid）。</summary>
    public ObservableCollection<MiniProgramTrafficHitDto> Traffic { get; } = [];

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
                NotifyEnvironment();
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
                OnPropertyChanged(nameof(CanScanRisks));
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

    /// <summary>当前预览是否为美化视图（JSON / WXML / WXSS 排版后）。</summary>
    public bool IsBeautified
    {
        get => _isBeautified;
        private set => SetProperty(ref _isBeautified, value);
    }

    /// <summary>美化说明（未做排版的类型给出原因；空串表示无说明）。</summary>
    public string PreviewNotice
    {
        get => _previewNotice;
        private set => SetProperty(ref _previewNotice, value);
    }

    /// <summary>是否已扫描出本机候选包。</summary>
    public bool HasSources => Sources.Count > 0;

    /// <summary>本机候选摘要。</summary>
    public string SourceSummary =>
        Sources.Count == 0
            ? "尚未扫描"
            : $"发现 {Sources.Count} 个候选包（默认位置：我的文档下微信 Applet 目录；只读，不复制）";

    /// <summary>是否已扫描出静态风险条目。</summary>
    public bool HasRisks => Risks.Count > 0;

    /// <summary>风险摘要（等级计数）。</summary>
    public string RiskSummary =>
        Risks.Count == 0
            ? "尚未扫描"
            : $"命中 {Risks.Count} 条 · 高 {Risks.Count(risk => risk.Level == "High")} / 中 {Risks.Count(risk => risk.Level == "Medium")} / 其余 {Risks.Count(risk => risk.Level is not ("High" or "Medium"))}";

    /// <summary>是否已关联到小程序流量。</summary>
    public bool HasTraffic => Traffic.Count > 0;

    /// <summary>关联流量摘要。</summary>
    public string TrafficSummary =>
        Traffic.Count == 0
            ? "尚未关联"
            : $"{Traffic.Count} 条流量 · {Traffic.Select(hit => hit.AppId).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个小程序";

    /// <summary>顶部环境条（授权态 / 包 / 候选 / 高危 / 关联流量的一行总览）。</summary>
    public string EnvironmentText
    {
        get
        {
            var unpacked = Packages.Count(package => string.Equals(package.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal));
            var highRisks = Risks.Count(risk => risk.Level == "High");
            return $"授权{(IsConsentAccepted ? "已确认" : "未确认")} · 包 {Packages.Count}（已解包 {unpacked}） · 候选 {Sources.Count} · 高危 {highRisks} · 关联流量 {Traffic.Count}";
        }
    }

    /// <summary>是否可对当前包做风险扫描（已授权、已选中且已解包）。</summary>
    public bool CanScanRisks => IsConsentAccepted
        && SelectedPackage is { } package
        && string.Equals(package.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal);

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
            IsBeautified = false;
            PreviewNotice = string.Empty;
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

    /// <summary>扫描本机常见位置的小程序包（只读；找到后由用户点选导入）。</summary>
    /// <param name="roots">自定义扫描根目录（空 = 常见位置；测试用）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> DiscoverSourcesAsync(IReadOnlyList<string>? roots = null, CancellationToken ct = default)
    {
        try
        {
            var result = await _discoverSources.ExecuteAsync(roots, 200, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：扫描本机：{FormatError(result.Error)}";
                return false;
            }

            Sources.Clear();
            foreach (var source in result.Value)
            {
                Sources.Add(source);
            }

            OnPropertyChanged(nameof(HasSources));
            OnPropertyChanged(nameof(SourceSummary));
            NotifyEnvironment();
            StatusText = Sources.Count == 0
                ? "扫描完成：常见位置未找到 .wxapkg；可用「导入」手动选择文件。"
                : $"扫描完成：{SourceSummary}";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：扫描本机异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>导入一条本机候选（appid 用路径推断值；推断不到则留空由用户补填）。</summary>
    /// <param name="source">候选包。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<MiniProgramPackageDto?> ImportSourceAsync(MiniProgramSourceDto source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var imported = await ImportAsync(source.Path, source.AppId, ct).ConfigureAwait(true);
        if (imported is not null)
        {
            Sources.Remove(source);
            OnPropertyChanged(nameof(HasSources));
            OnPropertyChanged(nameof(SourceSummary));
            NotifyEnvironment();
        }

        return imported;
    }

    /// <summary>打开当前文件的「美化视图」（JSON / WXML / WXSS 排版；JS / WXS 原样并说明原因）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> BeautifyAsync(CancellationToken ct = default)
    {
        if (SelectedPackage is not { } package || SelectedFile is not { } file)
        {
            StatusText = "失败：请先选择要查看的产物文件。";
            return false;
        }

        try
        {
            var result = await _readDecoded.ExecuteAsync(package.Id, file.Path, MaxFileReadBytes, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：排版 {file.Path}：{FormatError(result.Error)}";
                return false;
            }

            var decoded = result.Value;
            IsFileBinary = false;
            IsFileTruncated = decoded.Truncated;
            IsBeautified = true;
            FileContent = decoded.Text;
            PreviewNotice = decoded.Notice ?? string.Empty;
            StatusText = decoded.Formatted
                ? $"已排版：{decoded.Path}（{decoded.Kind}）"
                : $"未排版：{decoded.Path}（{decoded.Kind}）：{decoded.Notice}";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：排版异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>对当前包做静态风险扫描（只读文本类文件，不执行任何包内代码）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> ScanRisksAsync(CancellationToken ct = default)
    {
        if (SelectedPackage is not { } package)
        {
            StatusText = "失败：请先选择要扫描的小程序包。";
            return false;
        }

        if (!string.Equals(package.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal))
        {
            StatusText = "失败：请先解包该小程序包再扫描。";
            return false;
        }

        try
        {
            var result = await _scanRisks.ExecuteAsync(package.Id, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：风险扫描 {package.DisplayName}：{FormatError(result.Error)}";
                return false;
            }

            Risks.Clear();
            foreach (var risk in result.Value)
            {
                Risks.Add(risk);
            }

            OnPropertyChanged(nameof(HasRisks));
            OnPropertyChanged(nameof(RiskSummary));
            NotifyEnvironment();
            StatusText = Risks.Count == 0
                ? $"已扫描：{package.DisplayName} 未命中规则（仅静态提示，不等于安全结论）。"
                : $"已扫描：{package.DisplayName} {RiskSummary}（仅静态提示，不等于安全结论）。";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：风险扫描异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>把最近抓包会话里归属到小程序的事务关联出来（只读；appid 来自 Referer，不做启发式猜测）。</summary>
    /// <param name="sessionId">指定会话；空 = 最近几个会话。</param>
    /// <param name="appId">限定 appid；空 = 当前选中包的 appid。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> MatchTrafficAsync(long? sessionId = null, string? appId = null, CancellationToken ct = default)
    {
        if (!IsConsentAccepted)
        {
            StatusText = "失败：请先确认合规授权再关联流量。";
            return false;
        }

        var target = string.IsNullOrWhiteSpace(appId) ? SelectedPackage?.AppId : appId.Trim();
        try
        {
            var result = await _findTraffic.ExecuteAsync(sessionId, target, 50, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：关联流量：{FormatError(result.Error)}";
                return false;
            }

            Traffic.Clear();
            foreach (var hit in result.Value)
            {
                Traffic.Add(hit);
            }

            OnPropertyChanged(nameof(HasTraffic));
            OnPropertyChanged(nameof(TrafficSummary));
            NotifyEnvironment();
            StatusText = Traffic.Count == 0
                ? string.IsNullOrWhiteSpace(target)
                    ? "未找到归属到小程序的流量：最近会话里没有带 servicewechat.com Referer 的请求。"
                    : $"未找到 appid「{target}」的流量：请确认抓包时小程序走的是本机代理。"
                : $"已关联 {TrafficSummary}（来源：Referer 中的 appid）。";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：关联流量异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>按保留策略清理旧包（默认保留最新 20 个，不按时间清理）。</summary>
    /// <param name="maxPackages">保留包数量。</param>
    /// <param name="maxAgeDays">最大保留天数（≤0 表示不按时间清理）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<int> ApplyRetentionAsync(int maxPackages = 20, int maxAgeDays = 0, CancellationToken ct = default)
    {
        try
        {
            var result = await _retention.ExecuteAsync(maxPackages, maxAgeDays, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：清理旧包：{FormatError(result.Error)}";
                return 0;
            }

            var deleted = result.Value.Count;
            await LoadPackagesAsync(SelectedPackage?.Id, updateStatus: false, ct).ConfigureAwait(true);
            StatusText = deleted == 0
                ? $"无需清理：当前包数未超过保留上限（{maxPackages} 个{(maxAgeDays > 0 ? $"，保留 {maxAgeDays} 天" : string.Empty)}）。"
                : $"已清理 {deleted} 个旧包（保留上限 {maxPackages} 个{(maxAgeDays > 0 ? $"，保留 {maxAgeDays} 天" : string.Empty)}）。";
            return deleted;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：清理旧包异常：{ex.Message}";
            return 0;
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

        NotifyEnvironment();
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
        IsBeautified = false;
        PreviewNotice = string.Empty;
        Risks.Clear();
        OnPropertyChanged(nameof(HasRisks));
        OnPropertyChanged(nameof(RiskSummary));
        NotifyEnvironment();
    }

    private void ClearData()
    {
        Packages.Clear();
        SelectedPackage = null;
        AppIdInput = string.Empty;
        Traffic.Clear();
        OnPropertyChanged(nameof(HasTraffic));
        OnPropertyChanged(nameof(TrafficSummary));
        ClearFiles();
    }

    private void NotifyEnvironment() => OnPropertyChanged(nameof(EnvironmentText));

    private static string FormatError(ErrorInfo? error) =>
        error is null ? "未知错误" : $"{error.Message}（{error.Code}）";
}
