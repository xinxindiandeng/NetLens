namespace NetLens.Kernel.Models;

/// <summary>可更新组件类别（主文档 §3.8.1）。</summary>
public enum UpdateComponentKind
{
    /// <summary>主程序核心。</summary>
    Core,

    /// <summary>模块程序集。</summary>
    Module,

    /// <summary>Worker 进程组件。</summary>
    Worker,

    /// <summary>特权 Helper。</summary>
    Helper,

    /// <summary>知识包。</summary>
    KnowledgePack,

    /// <summary>插件。</summary>
    Plugin,

    /// <summary>语言包。</summary>
    LanguagePack,

    /// <summary>主题。</summary>
    Theme,

    /// <summary>规则包。</summary>
    Rules,
}
