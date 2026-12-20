namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>解析管线显式工厂：装配内置解析器注册表，并按可用性挂接可选的未知协议兜底解析器（如 TShark）。</summary>
public static class DissectorPipelineFactory
{
    /// <summary>创建解析管线。</summary>
    /// <param name="log">日志接收器（缺省丢弃）。</param>
    /// <param name="fallback">可选的未知协议兜底解析器；非 <c>null</c> 时启用 <see cref="DissectionOptions.EnableTSharkFallback"/>。</param>
    /// <param name="options">解析选项；缺省时在挂接兜底解析器的情况下自动开启兜底开关。</param>
    public static DissectorPipeline Create(ILogSink? log = null, IFallbackDissector? fallback = null, DissectionOptions? options = null)
    {
        var registry = DissectionModule.CreateDefaultRegistry();
        if (fallback is not null)
        {
            registry.RegisterFallback(fallback);
        }

        var effective = options ?? (fallback is null ? new DissectionOptions() : new DissectionOptions(EnableTSharkFallback: true));
        return new DissectorPipeline(registry, log, effective);
    }
}
