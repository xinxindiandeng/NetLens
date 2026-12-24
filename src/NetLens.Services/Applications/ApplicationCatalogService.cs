namespace NetLens.Services.Applications;

using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>运行中应用列表结果：区分“可用但为空”与“平台/能力不可用”。</summary>
/// <param name="Processes">按名称（忽略大小写）与 PID 排序的进程快照；顺序即 <c>netlens apps</c> 的序号基准。</param>
/// <param name="Available">进程枚举能力是否可用。</param>
/// <param name="UnavailableReason">不可用时的原因。</param>
public sealed record ApplicationListing(
    IReadOnlyList<RunningProcessInfo> Processes,
    bool Available,
    string? UnavailableReason);

/// <summary>
/// 应用目录与选择服务：列出运行中进程，把 <c>--app</c> 选择器解析为不可变 <see cref="AppCaptureScope"/>。
/// 选择器语义与 <c>netlens apps</c> 列表顺序绑定（序号/ <c>#序号</c> 一致），解析失败返回结构化错误（不抛异常）。
/// </summary>
public sealed class ApplicationCatalogService
{
    private const string HintListApps = "运行 netlens apps 查看运行中的应用及序号。";
    private readonly IApplicationCatalog _catalog;

    /// <summary>构造应用目录服务。</summary>
    public ApplicationCatalogService(IApplicationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
    }

    /// <summary>进程枚举能力是否可用（转发底层目录探测；不可用时给出面向用户的原因）。</summary>
    /// <param name="reason">不可用原因（可用时为 <c>null</c>）。</param>
    public bool IsAvailable(out string? reason) => _catalog.IsAvailable(out reason);

    /// <summary>列出当前运行中的应用（排序稳定：名称忽略大小写升序，其次 PID 升序）。</summary>
    public ApplicationListing List()
    {
        if (!_catalog.IsAvailable(out var reason))
        {
            return new ApplicationListing(Array.Empty<RunningProcessInfo>(), false, reason);
        }

        try
        {
            var processes = _catalog.ListProcesses()
                .Where(process => process.Pid > 0 && !string.IsNullOrWhiteSpace(process.Name))
                .OrderBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(process => process.Pid)
                .ToList();
            return new ApplicationListing(processes, true, null);
        }
        catch (NetLensException ex)
        {
            return new ApplicationListing(Array.Empty<RunningProcessInfo>(), false, ex.Error.Message);
        }
    }

    /// <summary>
    /// 解析应用选择器集合为抓包范围。支持：
    /// <list type="bullet">
    /// <item><description><c>序号</c> 或 <c>#序号</c>：<c>netlens apps</c> 列表中的序号（固定该进程实例）；</description></item>
    /// <item><description><c>pid:&lt;PID&gt;</c>：按 PID 固定该进程实例（用启动时间拦截 PID 复用）；</description></item>
    /// <item><description>名称（含或不含 <c>.exe</c>）：按应用身份匹配全部实例与抓包期间新启动的实例；</description></item>
    /// <item><description>包含路径分隔符的路径（完整路径、路径片段或未运行的 <c>.exe</c> 完整路径）：按路径身份匹配。</description></item>
    /// </list>
    /// </summary>
    /// <param name="selectors">用户输入的选择器列表（至少一个）。</param>
    /// <param name="includeChildren">是否包含所选目标的子进程树。</param>
    public Result<AppCaptureScope> ResolveScope(IReadOnlyList<string>? selectors, bool includeChildren = false)
    {
        if (selectors is null || selectors.Count == 0)
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.no_target",
                "至少指定一个应用选择器（--app）。",
                Hint: HintListApps));
        }

        var listing = List();
        if (!listing.Available)
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.catalog_unavailable",
                $"应用选择不可用：{listing.UnavailableReason ?? "当前平台不支持"}",
                Hint: "当前版本应用选择仅支持 Windows；其他系统请使用 --iface 网卡抓包或离线导入。"));
        }

        var targets = new List<AppCaptureTarget>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in selectors)
        {
            var selector = raw?.Trim() ?? string.Empty;
            if (selector.Length == 0)
            {
                return Result<AppCaptureScope>.Failure(InvalidSelector("应用选择器不能为空。"));
            }

            if (!TryResolveOne(selector, listing.Processes, out var target, out var error))
            {
                return Result<AppCaptureScope>.Failure(error!);
            }

            var key = TargetKey(target!);
            if (seen.Add(key))
            {
                targets.Add(target!);
            }
        }

        return Result<AppCaptureScope>.Success(new AppCaptureScope(targets, includeChildren));
    }

    private static bool TryResolveOne(
        string selector,
        IReadOnlyList<RunningProcessInfo> processes,
        out AppCaptureTarget? target,
        out ErrorInfo? error)
    {
        target = null;
        error = null;

        // 1) #序号 或 纯数字 → 列表序号（与 netlens apps 一致）。
        if (selector.StartsWith('#'))
        {
            if (!int.TryParse(selector[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var hashIndex) || hashIndex <= 0)
            {
                error = InvalidSelector($"无效的应用序号：{selector}（应为 #1 这类正整数）。");
                return false;
            }

            return TryResolveIndex(hashIndex, selector, processes, out target, out error);
        }

        if (int.TryParse(selector, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            return TryResolveIndex(index, selector, processes, out target, out error);
        }

        // 2) pid:<PID> → 固定进程实例。
        if (selector.StartsWith("pid:", StringComparison.OrdinalIgnoreCase))
        {
            var pidText = selector[4..].Trim();
            if (!int.TryParse(pidText, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                error = InvalidSelector($"无效的 PID：{selector}（应为 pid:1234 这类格式）。");
                return false;
            }

            foreach (var process in processes)
            {
                if (process.Pid == pid)
                {
                    target = CreatePinned(process, selector);
                    return true;
                }
            }

            error = NotFound($"找不到 PID 为 {pid} 的运行中进程。");
            return false;
        }

        // 3) 含路径分隔符 → 路径选择器（完整路径、唯一片段或未运行应用的 .exe 路径）。
        if (selector.Contains('\\') || selector.Contains('/'))
        {
            return TryResolvePath(selector, processes, out target, out error);
        }

        // 4) 其他 → 名称选择器（按应用身份，包含未来新实例）。
        var normalizedName = AppIdentityFactory.NormalizeName(selector);
        if (normalizedName == "unknown")
        {
            error = InvalidSelector($"无效的应用名称：{selector}。");
            return false;
        }

        target = new AppCaptureTarget(
            AppId: AppIdentityFactory.CreateForName(normalizedName),
            Name: normalizedName,
            Label: selector);
        return true;
    }

    private static bool TryResolveIndex(
        int index,
        string selector,
        IReadOnlyList<RunningProcessInfo> processes,
        out AppCaptureTarget? target,
        out ErrorInfo? error)
    {
        target = null;
        error = null;
        if (index < 1 || index > processes.Count)
        {
            error = NotFound($"应用序号超出范围：{index}（可用范围 1–{processes.Count}）。按 PID 选择请使用 pid:<PID>。");
            return false;
        }

        target = CreatePinned(processes[index - 1], selector);
        return true;
    }

    private static bool TryResolvePath(
        string selector,
        IReadOnlyList<RunningProcessInfo> processes,
        out AppCaptureTarget? target,
        out ErrorInfo? error)
    {
        target = null;
        error = null;
        var exact = AppIdentityFactory.TryNormalizePath(selector);
        if (exact is not null)
        {
            foreach (var process in processes)
            {
                if (AppIdentityFactory.TryNormalizePath(process.Path) is { } candidate &&
                    string.Equals(candidate, exact, StringComparison.OrdinalIgnoreCase))
                {
                    target = CreatePathTarget(exact, selector);
                    return true;
                }
            }
        }

        // 未精确命中：按路径片段匹配运行中的应用，唯一路径才接受；多条不同路径报歧义。
        var needle = selector.Trim().ToLowerInvariant();
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in processes)
        {
            if (AppIdentityFactory.TryNormalizePath(process.Path) is { } candidate &&
                candidate.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(candidate);
            }
        }

        if (matches.Count == 1)
        {
            target = CreatePathTarget(matches.First(), selector);
            return true;
        }

        if (matches.Count > 1)
        {
            var candidates = string.Join("; ", matches.Take(3));
            error = new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.ambiguous",
                $"路径选择器匹配到多个应用：{candidates}。",
                Hint: "请改用完整路径或 netlens apps 列表中的序号。");
            return false;
        }

        // 允许预先指定“尚未启动”的完整 .exe 路径（未来新实例），按路径身份匹配。
        if (selector.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && exact is not null)
        {
            target = CreatePathTarget(exact, selector);
            return true;
        }

        error = new ErrorInfo(
            ErrorKind.NotFound,
            "capture.app.not_found",
            $"找不到路径匹配的运行中应用：{selector}",
            Hint: HintListApps);
        return false;
    }

    private static AppCaptureTarget CreatePinned(RunningProcessInfo process, string label) =>
        new(
            AppId: AppIdentityFactory.Create(process.Name, process.Path),
            Name: process.Name,
            Path: AppIdentityFactory.TryNormalizePath(process.Path),
            Pid: process.Pid,
            StartTimeUtcTicks: process.StartTimeUtc?.UtcTicks,
            Label: label);

    private static AppCaptureTarget CreatePathTarget(string normalizedPath, string label) =>
        new(
            AppId: AppIdentityFactory.CreateForPath(normalizedPath),
            Path: normalizedPath,
            Label: label);

    private static string TargetKey(AppCaptureTarget target) =>
        target.IsPinned
            ? $"pid:{target.Pid}:{target.StartTimeUtcTicks}"
            : !string.IsNullOrEmpty(target.Path) ? $"path:{target.Path}" : $"name:{target.Name}";

    private static ErrorInfo InvalidSelector(string message) => new(
        ErrorKind.Validation,
        "capture.app.invalid_selector",
        message,
        Hint: "示例：--app chrome、--app \"C:\\Program Files\\App\\app.exe\"、--app 1、--app pid:1234。");

    private static ErrorInfo NotFound(string message) => new(
        ErrorKind.NotFound,
        "capture.app.not_found",
        message,
        Hint: HintListApps);
}
