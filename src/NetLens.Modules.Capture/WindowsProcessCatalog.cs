namespace NetLens.Modules.Capture;

using System.Diagnostics;
using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// Windows 运行中进程目录（Toolhelp32 快照 + <c>QueryFullProcessImageNameW</c> + <c>GetProcessTimes</c> +
/// <c>EnumWindows</c> 窗口存在性 + 令牌提升态 + 文件版本发布者）。只读进程名/路径/启动时间/父 PID、
/// 是否有可见顶层窗口（仅判断存在性，不读取窗口标题文本）、是否以管理员提升态运行、发布者（公司名）；
/// 不读命令行（主文档 §21.8 隐私约定）。<see cref="ListProcessesBasic"/> 快速路径仍只返回 PID/名称/父 PID。
/// </summary>
public sealed class WindowsProcessCatalog : IApplicationCatalog
{
    private const uint SnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint QueryFullProcessImageName = 0;
    private const uint TokenQuery = 0x0008;
    private const int TokenElevation = 20;
    private const uint GwOwner = 4;
    private const int MaxPathChars = 1024;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    private static readonly bool IsWindows = OperatingSystem.IsWindows();

    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        if (!IsWindows)
        {
            reason = "当前版本按应用抓包仅支持 Windows。";
            return false;
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public IReadOnlyList<RunningProcessInfo> ListProcesses()
    {
        var basic = ListProcessesBasic();
        var windowedPids = IsWindows ? EnumerateWindowedPids() : new HashSet<int>();
        var publishers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RunningProcessInfo>(basic.Count);
        foreach (var process in basic)
        {
            ReadProcessDetails(process.Pid, out var path, out var startTimeUtc, out var isElevated);
            result.Add(process with
            {
                Path = path,
                StartTimeUtc = startTimeUtc,
                HasWindow = windowedPids.Contains(process.Pid),
                IsElevated = isElevated,
                Publisher = IsWindows ? ReadPublisher(path, publishers) : null,
            });
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyList<RunningProcessInfo> ListProcessesBasic()
    {
        if (!IsWindows)
        {
            return Array.Empty<RunningProcessInfo>();
        }

        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == InvalidHandleValue)
        {
            return Array.Empty<RunningProcessInfo>();
        }

        var result = new List<RunningProcessInfo>(256);
        try
        {
            var entry = new ProcessEntry32W { Size = (uint)Marshal.SizeOf<ProcessEntry32W>() };
            if (!Process32FirstW(snapshot, ref entry))
            {
                return result;
            }

            do
            {
                if (entry.ProcessId == 0 || string.IsNullOrWhiteSpace(entry.ExeFile))
                {
                    continue;
                }

                result.Add(new RunningProcessInfo((int)entry.ProcessId, entry.ExeFile, ParentPid: (int)entry.ParentProcessId));
            }
            while (Process32NextW(snapshot, ref entry));
        }
        finally
        {
            _ = CloseHandle(snapshot);
        }

        return result;
    }

    /// <inheritdoc />
    public RunningProcessInfo? TryDescribe(int pid)
    {
        if (!IsWindows || pid <= 0)
        {
            return null;
        }

        ReadProcessDetails(pid, out var path, out var startTimeUtc, out _);
        if (path is null && startTimeUtc is null)
        {
            return null;
        }

        return new RunningProcessInfo(pid, DeriveName(path), path, startTimeUtc);
    }

    private static string DeriveName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFileName(path);
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static void ReadProcessDetails(int pid, out string? path, out DateTimeOffset? startTimeUtc, out bool isElevated)
    {
        path = null;
        startTimeUtc = null;
        isElevated = false;
        var process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (process == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var buffer = new char[MaxPathChars];
            var length = (uint)buffer.Length;
            if (QueryFullProcessImageNameW(process, QueryFullProcessImageName, buffer, ref length) && length > 0)
            {
                path = new string(buffer, 0, (int)Math.Min(length, (uint)buffer.Length));
            }

            if (GetProcessTimes(process, out var creation, out _, out _, out _))
            {
                var fileTime = ((long)creation.HighDateTime << 32) | creation.LowDateTime;
                startTimeUtc = AppIdentityFactory.FromFileTimeUtc(fileTime);
            }

            isElevated = IsTokenElevated(process);
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>查询进程令牌是否为提升态（管理员）；无权限或查询失败按 <c>false</c> 处理，不抛异常。</summary>
    private static bool IsTokenElevated(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token))
        {
            return false;
        }

        try
        {
            return GetTokenInformation(token, TokenElevation, out uint elevation, sizeof(uint), out _) && elevation != 0;
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    /// <summary>
    /// 枚举有可见顶层窗口（且非附属窗口、标题非空）的进程 PID 集合：只判断窗口是否存在与标题长度，
    /// 不读取标题文本（隐私约定 §21.8）。最小化但保留窗口的进程仍在集合内。
    /// </summary>
    private static HashSet<int> EnumerateWindowedPids()
    {
        var pids = new HashSet<int>();
        _ = EnumWindows(
            (hwnd, lParam) =>
            {
                if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GwOwner) != IntPtr.Zero || GetWindowTextLengthW(hwnd) <= 0)
                {
                    return true;
                }

                var threadId = GetWindowThreadProcessId(hwnd, out var processId);
                if (threadId != 0 && processId != 0)
                {
                    pids.Add((int)processId);
                }

                return true;
            },
            IntPtr.Zero);
        return pids;
    }

    /// <summary>读取可执行文件的发布者（文件版本公司名）；同一次枚举内按路径缓存，失败返回 <c>null</c>。</summary>
    private static string? ReadPublisher(string? path, Dictionary<string, string?> cache)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (cache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        string? publisher = null;
        try
        {
            if (File.Exists(path))
            {
                var company = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim();
                publisher = string.IsNullOrWhiteSpace(company) ? null : company;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            publisher = null;
        }

        cache[path] = publisher;
        return publisher;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32W
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;

        public override readonly string ToString() => ExeFile ?? string.Empty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref ProcessEntry32W lppe);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, [Out] char[] lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(IntPtr hProcess, out FileTime creationTime, out FileTime exitTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, out uint tokenInformation, int tokenInformationLength, out int returnLength);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextLengthW(IntPtr hwnd);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
