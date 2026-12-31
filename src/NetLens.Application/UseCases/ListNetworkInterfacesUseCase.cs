namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Primitives;
using NetLens.Services.Capture;

/// <summary>用例：列出当前可抓包的网络接口及驱动可用状态（供控制台抓包选择 --iface）。</summary>
public sealed class ListNetworkInterfacesUseCase
{
    private readonly NetworkInterfaceService _interfaces;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public ListNetworkInterfacesUseCase(NetworkInterfaceService interfaces, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(interfaces);
        ArgumentNullException.ThrowIfNull(runner);
        _interfaces = interfaces;
        _runner = runner;
    }

    /// <summary>执行接口枚举；驱动不可用时返回 <c>Available=false</c> 的列表而非失败。</summary>
    public Task<Result<NetworkInterfaceListDto>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "list-network-interfaces",
            token =>
            {
                token.ThrowIfCancellationRequested();
                var listing = _interfaces.List();
                var primaryId = _interfaces.Resolve("auto") is { IsSuccess: true, Value: { } primary } ? primary.Id : null;
                var items = listing.Interfaces.Count == 0
                    ? (IReadOnlyList<NetworkInterfaceDto>)Array.Empty<NetworkInterfaceDto>()
                    : [.. listing.Interfaces.Select(item => DtoMapper.ToDto(item, string.Equals(item.Id, primaryId, StringComparison.OrdinalIgnoreCase)))];
                return Task.FromResult(Result<NetworkInterfaceListDto>.Success(new NetworkInterfaceListDto(items, listing.Available, listing.UnavailableReason)));
            },
            ct);
}
