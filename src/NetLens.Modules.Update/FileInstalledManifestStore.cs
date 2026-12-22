namespace NetLens.Modules.Update;

using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>已安装组件/文件清单 JSON 存储（<c>installed.json</c>）。</summary>
public sealed class FileInstalledManifestStore : IInstalledManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _sync = new();
    private readonly string _path;
    private readonly IClock _clock;
    private InstalledManifest? _cache;

    /// <summary>创建清单存储。</summary>
    /// <param name="stateDirectory">状态目录。</param>
    /// <param name="clock">时钟（可选）。</param>
    public FileInstalledManifestStore(string stateDirectory, IClock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        var full = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(full);
        _path = Path.Combine(full, "installed.json");
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public Task<InstalledManifest> LoadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            return Task.FromResult(EnsureLoadedLocked());
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(InstalledManifest manifest, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            _cache = manifest;
            var temp = _path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions));
                File.Move(temp, _path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public bool TryGetFileHash(string relativePath, out string sha256)
    {
        sha256 = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        lock (_sync)
        {
            var manifest = EnsureLoadedLocked();
            var normalized = relativePath.Replace('\\', '/').TrimStart('/');
            foreach (var file in manifest.Files)
            {
                if (string.Equals(file.Path.Replace('\\', '/').TrimStart('/'), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    sha256 = file.Sha256;
                    return true;
                }
            }

            return false;
        }
    }

    private InstalledManifest EnsureLoadedLocked()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        if (File.Exists(_path))
        {
            try
            {
                var text = File.ReadAllText(_path);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var loaded = JsonSerializer.Deserialize<InstalledManifest>(text, JsonOptions);
                    if (loaded is not null)
                    {
                        _cache = loaded;
                        return loaded;
                    }
                }
            }
            catch (JsonException)
            {
                // 清单损坏时回退空清单。
            }
        }

        _cache = new InstalledManifest(1, new SemanticVersion(0, 1, 0), [], [], _clock.UtcNow);
        return _cache;
    }
}
