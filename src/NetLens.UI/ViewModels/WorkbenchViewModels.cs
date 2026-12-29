namespace NetLens.UI;

/// <summary>应用 / Web 两个事务工作台视图模型的组合持有者（组合根按通道各建一个单例，供外壳视图模型装配）。</summary>
/// <param name="app">应用通道工作台视图模型。</param>
/// <param name="web">Web 通道工作台视图模型。</param>
internal sealed class WorkbenchViewModels(TxnWorkbenchViewModel app, TxnWorkbenchViewModel web)
{
    /// <summary>应用通道工作台视图模型。</summary>
    public TxnWorkbenchViewModel App { get; } = app ?? throw new ArgumentNullException(nameof(app));

    /// <summary>Web 通道工作台视图模型。</summary>
    public TxnWorkbenchViewModel Web { get; } = web ?? throw new ArgumentNullException(nameof(web));
}
