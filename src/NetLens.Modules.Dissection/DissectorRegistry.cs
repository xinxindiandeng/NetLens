namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>解析器注册表：按协议显式注册/解析，无反射扫描。</summary>
public sealed class DissectorRegistry
{
    private readonly Dictionary<ProtocolId, IDissector> _dissectors = [];
    private IFallbackDissector? _fallback;

    /// <summary>已注册解析器数量（不含兜底解析器）。</summary>
    public int Count => _dissectors.Count;

    /// <summary>是否已注册未知协议兜底解析器。</summary>
    public bool HasFallback => _fallback is not null;

    /// <summary>注册解析器；同一协议重复注册抛 <see cref="NetLensException"/>。</summary>
    public void Register(IDissector dissector)
    {
        ArgumentNullException.ThrowIfNull(dissector);
        if (!_dissectors.TryAdd(dissector.Protocol, dissector))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "dissection.registry.duplicate",
                $"协议 {dissector.Protocol} 的解析器已注册。"));
        }
    }

    /// <summary>注册未知协议兜底解析器（可选、至多一个；重复注册抛 <see cref="NetLensException"/>）。</summary>
    public void RegisterFallback(IFallbackDissector fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (_fallback is not null)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "dissection.registry.fallback_duplicate",
                "未知协议兜底解析器已注册。"));
        }

        _fallback = fallback;
    }

    /// <summary>按协议解析解析器。</summary>
    public bool TryResolve(ProtocolId protocol, out IDissector dissector) =>
        _dissectors.TryGetValue(protocol, out dissector!);

    /// <summary>取得已注册的未知协议兜底解析器。</summary>
    public bool TryResolveFallback(out IFallbackDissector fallback)
    {
        fallback = _fallback!;
        return _fallback is not null;
    }

    /// <summary>列出全部已注册解析器元数据。</summary>
    public IReadOnlyList<DissectorMetadata> Metadata()
    {
        var list = new List<DissectorMetadata>(_dissectors.Count);
        foreach (var dissector in _dissectors.Values)
        {
            list.Add(dissector.Metadata);
        }

        return list;
    }
}
