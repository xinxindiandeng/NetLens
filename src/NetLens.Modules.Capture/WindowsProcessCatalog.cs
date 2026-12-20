namespace NetLens.Modules.Capture;

using System.Runtime.InteropServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// Windows 运行中进程目录（Toolhelp32 快照 + <c>QueryFullProcessImageNameW</c> + <c>GetProcessTimes</c>）。
/// 只读进程名/路径/启动时间/父 PID，不读命令行与窗口标题（主文档 §21.14 最小权限）。
/// </summary>
public sealed class WindowsProcessCatalog : IApplicationCatalog
{
    private const uint SnapProcess = 0x00000002;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint QueryFullProcessImageName = 0;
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
        var result = new List<RunningProcessInfo>(basic.Count);
        foreach (var process in basic)
        {
            ReadProcessDetails(process.Pid, out var path, out var startTimeUtc);
            result.Add(process with { Path = path, StartTimeUtc = startTimeUtc });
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

        ReadProcessDetails(pid, out var path, out var startTimeUtc);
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

    private static void ReadProcessDetails(int pid, out string? path, out DateTimeOffset? startTimeUtc)
    {
        path = null;
        startTimeUtc = null;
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
        }
        finally
        {
            _ = CloseHandle(process);
        }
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
}
