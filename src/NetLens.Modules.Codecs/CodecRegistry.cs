namespace NetLens.Modules.Codecs;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>编解码链模块（M09）装配入口：可选懒加载；默认注册全部内置编解码器。</summary>
public sealed class CodecsModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "codecs",
        "编解码链（Hex / Base64 / URL / XOR / Gzip / Brotli / 哈希 / AES）",
        "NetLens.Modules.Codecs",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 150);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}

/// <summary>编解码器注册表（M09）：显式登记与查找（按 Id 不区分大小写），重复登记后者覆盖。</summary>
public sealed class CodecRegistry
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Entry> _codecs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>按所属方创建内置注册表。</summary>
    public static CodecRegistry CreateDefault()
    {
        var registry = new CodecRegistry();
        foreach (var codec in BuiltInCodecs.All)
        {
            registry.Register(codec, "builtin");
        }

        return registry;
    }

    /// <summary>全部已登记编解码器摘要（按 Id 升序）。</summary>
    public IReadOnlyList<ICodec> All
    {
        get
        {
            lock (_sync)
            {
                return [.. _codecs.Values.OrderBy(entry => entry.Codec.Id, StringComparer.OrdinalIgnoreCase).Select(entry => entry.Codec)];
            }
        }
    }

    /// <summary>登记编解码器（空 Id 抛中文参数异常）。</summary>
    /// <param name="codec">编解码器实现。</param>
    /// <param name="owner">所属方（内置 <c>builtin</c> 或 <c>plugin:&lt;id&gt;</c>）。</param>
    public void Register(ICodec codec, string owner = "builtin")
    {
        ArgumentNullException.ThrowIfNull(codec);
        if (string.IsNullOrWhiteSpace(codec.Id))
        {
            throw new ArgumentException("编解码器 Id 不能为空。", nameof(codec));
        }

        lock (_sync)
        {
            _codecs[codec.Id.Trim()] = new Entry(codec, string.IsNullOrWhiteSpace(owner) ? "builtin" : owner);
        }
    }

    /// <summary>按 Id 查找；未找到返回 <c>null</c>。</summary>
    public ICodec? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (_sync)
        {
            return _codecs.TryGetValue(id.Trim(), out var entry) ? entry.Codec : null;
        }
    }

    /// <summary>按 Id 移除；成功返回 <c>true</c>。</summary>
    public bool Unregister(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        lock (_sync)
        {
            return _codecs.Remove(id.Trim());
        }
    }

    /// <summary>取登记所属方。</summary>
    public string? OwnerOf(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        lock (_sync)
        {
            return _codecs.TryGetValue(id.Trim(), out var entry) ? entry.Owner : null;
        }
    }

    private sealed record Entry(ICodec Codec, string Owner);
}

/// <summary>编解码器摘要（展示用）。</summary>
public sealed record CodecSummary(
    string Id,
    string Name,
    bool NeedsKey,
    bool NeedsIv,
    bool Streaming,
    bool PreservesLength,
    string Owner);
