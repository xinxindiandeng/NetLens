namespace NetLens.Services.Capture;

using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>网络接口列表结果：区分“可用但无接口”和“驱动/平台不可用”，便于界面与 CLI 给出准确提示。</summary>
public sealed record NetworkInterfaceListing(
    IReadOnlyList<NetworkInterfaceInfo> Interfaces,
    bool Available,
    string? UnavailableReason);

/// <summary>网络接口服务：枚举接口、解析 <c>--iface</c> 选择器、探测首选接口（只读，不持有抓包句柄）。</summary>
public sealed class NetworkInterfaceService
{
    private readonly INetworkInterfaceProvider _provider;

    /// <summary>构造网络接口服务。</summary>
    public NetworkInterfaceService(INetworkInterfaceProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    /// <summary>列出当前可抓包接口；驱动不可用或枚举异常时返回 <c>Available=false</c> 与原因，不抛异常。</summary>
    public NetworkInterfaceListing List()
    {
        if (!_provider.IsAvailable(out var reason))
        {
            return new NetworkInterfaceListing(Array.Empty<NetworkInterfaceInfo>(), false, reason);
        }

        try
        {
            return new NetworkInterfaceListing(_provider.GetInterfaces(), true, null);
        }
        catch (NetLensException ex)
        {
            return new NetworkInterfaceListing(Array.Empty<NetworkInterfaceInfo>(), false, ex.Error.Message);
        }
    }

    /// <summary>
    /// 解析接口选择器：
    /// 空 / <c>auto</c> → 首选接口（已启用且非环回、优先带非链路本地 IPv4 的网卡）；
    /// 正整数 → 列表中的 1 起始序号；设备 ID → 精确匹配；其他文本 → 名称/描述/ID 子串匹配（唯一命中才接受）。
    /// </summary>
    public Result<NetworkInterfaceInfo> Resolve(string? selector)
    {
        var listing = List();
        if (!listing.Available)
        {
            return Result<NetworkInterfaceInfo>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.interface.unavailable",
                $"实时抓包不可用：{listing.UnavailableReason ?? "未检测到抓包驱动"}",
                Hint: "Windows 请安装 Npcap；也可以改用 netlens import 导入离线抓包文件。"));
        }

        var interfaces = listing.Interfaces;
        if (interfaces.Count == 0)
        {
            return Result<NetworkInterfaceInfo>.Failure(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.interface.none",
                "未发现任何可抓包的网络接口。",
                Hint: "请确认网卡已启用且 Npcap 服务正在运行。"));
        }

        var text = selector?.Trim();
        if (string.IsNullOrEmpty(text) || string.Equals(text, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return Result<NetworkInterfaceInfo>.Success(ResolvePrimary(interfaces));
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            if (index >= 1 && index <= interfaces.Count)
            {
                return Result<NetworkInterfaceInfo>.Success(interfaces[index - 1]);
            }

            return Result<NetworkInterfaceInfo>.Failure(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.interface.not_found",
                $"接口序号超出范围：{index}（可用范围 1–{interfaces.Count}）。",
                Hint: "运行 netlens capture --list 查看可用接口。"));
        }

        foreach (var item in interfaces)
        {
            if (string.Equals(item.Id, text, StringComparison.OrdinalIgnoreCase))
            {
                return Result<NetworkInterfaceInfo>.Success(item);
            }
        }

        var exactNames = interfaces
            .Where(item => string.Equals(item.Name, text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (exactNames.Count == 1)
        {
            return Result<NetworkInterfaceInfo>.Success(exactNames[0]);
        }

        var matches = interfaces
            .Where(item =>
                item.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                (item.Description is not null && item.Description.Contains(text, StringComparison.OrdinalIgnoreCase)) ||
                item.Id.Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 1)
        {
            return Result<NetworkInterfaceInfo>.Success(matches[0]);
        }

        if (matches.Count == 0)
        {
            return Result<NetworkInterfaceInfo>.Failure(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.interface.not_found",
                $"找不到匹配的网络接口：{text}",
                Hint: "运行 netlens capture --list 查看可用接口。"));
        }

        var candidates = string.Join(", ", matches.Select(match => $"#{IndexOf(interfaces, match) + 1} {match.Name}"));
        return Result<NetworkInterfaceInfo>.Failure(new ErrorInfo(
            ErrorKind.Validation,
            "capture.interface.ambiguous",
            $"接口名称匹配到多个结果：{candidates}",
            Hint: "请改用序号（--iface N）或设备 ID 精确指定。"));
    }

    private NetworkInterfaceInfo ResolvePrimary(IReadOnlyList<NetworkInterfaceInfo> interfaces)
    {
        var primaryId = _provider.DetectPrimaryInterface();
        if (!string.IsNullOrEmpty(primaryId))
        {
            foreach (var item in interfaces)
            {
                if (string.Equals(item.Id, primaryId, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
        }

        // 驱动未给出首选：按“启用且非环回 → 启用 → 列表首项”的确定性回退顺序选择。
        return interfaces.FirstOrDefault(item => item.IsUp && !item.IsLoopback)
            ?? interfaces.FirstOrDefault(item => item.IsUp)
            ?? interfaces[0];
    }

    private static int IndexOf(IReadOnlyList<NetworkInterfaceInfo> interfaces, NetworkInterfaceInfo target)
    {
        for (var i = 0; i < interfaces.Count; i++)
        {
            if (ReferenceEquals(interfaces[i], target) || interfaces[i] == target)
            {
                return i;
            }
        }

        return -1;
    }
}
