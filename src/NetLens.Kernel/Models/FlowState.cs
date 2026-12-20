namespace NetLens.Kernel.Models;

/// <summary>流状态。</summary>
public enum FlowState
{
    New,
    SynSent,
    Established,
    FinWait,
    Closing,
    Closed,
    Reset,
    TimedOut,
}
