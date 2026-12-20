namespace NetLens.Kernel.Contracts;

/// <summary>空解析服务实现（单测/最小管线使用）。</summary>
public sealed class NullDissectionServices : IDissectionServices
{
    /// <summary>单例。</summary>
    public static NullDissectionServices Instance { get; } = new();

    private NullDissectionServices()
    {
    }
}
