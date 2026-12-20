namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Composition;
using NetLens.Kernel.Errors;

/// <summary>模块初始化上下文。</summary>
public sealed record ModuleContext(
    ComponentGraph Graph,
    IModuleRegistry Registry,
    IReadOnlyDictionary<string, object> Settings,
    ILogSink Log,
    IEventBus Events,
    HostProfile Host);
