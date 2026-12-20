namespace NetLens.Services.Capture;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>抓包源注册表：按源类型解析工厂，缺失时返回结构化错误（不静默降级）。</summary>
public sealed class CaptureSourceRegistry
{
    private readonly Dictionary<CaptureSourceKind, ICaptureSourceFactory> _factories = [];

    /// <summary>由工厂集合构造注册表（重复类型以先注册为准并抛错）。</summary>
    public CaptureSourceRegistry(IEnumerable<ICaptureSourceFactory> factories)
    {
        ArgumentNullException.ThrowIfNull(factories);
        foreach (var factory in factories)
        {
            Register(factory);
        }
    }

    /// <summary>已注册的源类型。</summary>
    public IReadOnlyList<CaptureSourceKind> Kinds => [.. _factories.Keys];

    /// <summary>注册源工厂。</summary>
    public void Register(ICaptureSourceFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        if (!_factories.TryAdd(factory.Kind, factory))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "capture.registry.duplicate",
                $"抓包源类型 {factory.Kind} 已注册。"));
        }
    }

    /// <summary>按类型解析工厂；不存在返回 <c>null</c>。</summary>
    public ICaptureSourceFactory? TryResolve(CaptureSourceKind kind) =>
        _factories.TryGetValue(kind, out var factory) ? factory : null;

    /// <summary>按类型解析工厂；不存在抛 <see cref="NetLensException"/>（Unsupported）。</summary>
    public ICaptureSourceFactory Resolve(CaptureSourceKind kind) =>
        TryResolve(kind) ?? throw new NetLensException(new ErrorInfo(
            ErrorKind.Unsupported,
            "capture.source.unavailable",
            $"当前宿主未提供抓包源：{kind}。",
            Hint: "请安装对应驱动/模块或改用离线文件导入。"));
}
