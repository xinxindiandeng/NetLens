namespace NetLens.Modules.WeChat;

using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.WeChat;

/// <summary>
/// 包记录存储：<c>{dataRoot}/packages.json</c> 单一文件 + 串行写入（原子改名），产物目录由服务管理。
/// ponytail: 上限为「几十个包」量级；需要并发/多进程时把本类替换为 SQLite 实现，契约不变。
/// </summary>
public sealed class FileWeChatPackageStore : IWeChatPackageStore, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _file;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>构造存储。</summary>
    /// <param name="rootDirectory">微信数据根目录（<c>data/wechat</c>）。</param>
    public FileWeChatPackageStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        Directory.CreateDirectory(rootDirectory);
        _file = Path.Combine(rootDirectory, "packages.json");
    }

    /// <inheritdoc />
    public async Task UpsertAsync(MiniProgramPackage package, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(package);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var items = await LoadAsync(ct).ConfigureAwait(false);
            var index = items.FindIndex(item => string.Equals(item.Id, package.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                items[index] = package;
            }
            else
            {
                items.Add(package);
            }

            await SaveAsync(items, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<MiniProgramPackage>> ListAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var items = await LoadAsync(ct).ConfigureAwait(false);
            return items.OrderByDescending(item => item.ModifiedAt).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<MiniProgramPackage?> GetAsync(string packageId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var items = await LoadAsync(ct).ConfigureAwait(false);
            return items.Find(item => string.Equals(item.Id, packageId, StringComparison.Ordinal));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string packageId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var items = await LoadAsync(ct).ConfigureAwait(false);
            items.RemoveAll(item => string.Equals(item.Id, packageId, StringComparison.Ordinal));
            await SaveAsync(items, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private async Task<List<MiniProgramPackage>> LoadAsync(CancellationToken ct)
    {
        if (!File.Exists(_file))
        {
            return [];
        }

        var json = await File.ReadAllTextAsync(_file, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<List<MiniProgramPackage>>(json, JsonOptions) ?? [];
    }

    private async Task SaveAsync(List<MiniProgramPackage> items, CancellationToken ct)
    {
        var temporary = _file + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(items, JsonOptions), ct).ConfigureAwait(false);
        File.Move(temporary, _file, overwrite: true);
    }
}
