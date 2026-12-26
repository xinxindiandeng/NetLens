namespace NetLens.Modules.DeviceBridge;

using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 设备统一注册表（M11）：内存保存已配对 / 已连接设备的在线状态与摘要，上限默认 64 台。
/// 线程安全；不持久化（重启后由配对表重建）。
/// </summary>
public sealed class DeviceRegistryService
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, DeviceEntry> _entries = [];

    /// <summary>构造设备注册表。</summary>
    /// <param name="maxDevices">设备上限（缺省 64，必须大于 0）。</param>
    public DeviceRegistryService(int maxDevices = 64)
    {
        if (maxDevices <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDevices), "设备上限必须大于 0。");
        }

        MaxDevices = maxDevices;
    }

    /// <summary>设备上限。</summary>
    public int MaxDevices { get; }

    /// <summary>当前设备数。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>全部设备（按名称、ID 排序的快照）。</summary>
    public IReadOnlyList<DeviceEntry> All
    {
        get
        {
            lock (_sync)
            {
                return [.. _entries.Values.OrderBy(item => item.Name, StringComparer.Ordinal).ThenBy(item => item.Id)];
            }
        }
    }

    /// <summary>登记设备（同 ID 视为更新）；名称为空或达到上限返回校验失败。</summary>
    /// <param name="entry">设备条目。</param>
    public Result<DeviceEntry> Register(DeviceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.Name))
        {
            return Result<DeviceEntry>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_name", "设备名称不能为空。"));
        }

        lock (_sync)
        {
            if (!_entries.ContainsKey(entry.Id) && _entries.Count >= MaxDevices)
            {
                return Result<DeviceEntry>.Failure(new ErrorInfo(ErrorKind.Validation, "device.registry_limit", $"设备注册表已达上限 {MaxDevices} 台。"));
            }

            _entries[entry.Id] = entry;
        }

        return Result<DeviceEntry>.Success(entry);
    }

    /// <summary>更新已有设备（不存在返回 NotFound）。</summary>
    /// <param name="entry">新条目。</param>
    public Result<DeviceEntry> Update(DeviceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_sync)
        {
            if (!_entries.ContainsKey(entry.Id))
            {
                return Result<DeviceEntry>.Failure(new ErrorInfo(ErrorKind.NotFound, "device.not_found", $"设备不存在：{entry.Id}。"));
            }

            _entries[entry.Id] = entry;
        }

        return Result<DeviceEntry>.Success(entry);
    }

    /// <summary>移除设备。</summary>
    /// <param name="deviceId">设备 ID。</param>
    public bool Remove(Guid deviceId)
    {
        lock (_sync)
        {
            return _entries.Remove(deviceId);
        }
    }

    /// <summary>按 ID 查询设备。</summary>
    /// <param name="deviceId">设备 ID。</param>
    /// <param name="entry">命中条目。</param>
    public bool TryGet(Guid deviceId, out DeviceEntry? entry)
    {
        lock (_sync)
        {
            return _entries.TryGetValue(deviceId, out entry);
        }
    }

    /// <summary>更新设备在线状态与最近可见时间。</summary>
    /// <param name="deviceId">设备 ID。</param>
    /// <param name="online">是否在线。</param>
    /// <param name="now">时间（缺省 UTC 当前）。</param>
    public bool SetOnline(Guid deviceId, bool online, DateTimeOffset? now = null)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(deviceId, out var existing))
            {
                return false;
            }

            _entries[deviceId] = existing with { Online = online, LastSeen = now ?? DateTimeOffset.UtcNow };
            return true;
        }
    }
}
