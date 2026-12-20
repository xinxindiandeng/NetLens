namespace NetLens.Kernel.Capabilities;

/// <summary>模块加载时机。</summary>
public enum ModuleLoadTrigger
{
    Startup,
    OnDemand,
    OnCaptureMode,
    OnFeatureUse,
    Never,
}
