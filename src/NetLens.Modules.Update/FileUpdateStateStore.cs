namespace NetLens.Modules.Update;

using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// 更新状态/设置 JSON 存储（<c>state.json</c>/<c>settings.json</c>；原子替换写入）。
/// 说明：<see cref="RecoverAsync"/> 仅读取已持久化状态，不解析 <c>NetLens.Updater</c> journal（事务恢复器未接入）。
/// </summary>
public sealed class FileUpdateStateStore : IUpdateStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _sync = new();
    private readonly string _statePath;
    private readonly string _settingsPath;
    private readonly IClock _clock;

    /// <summary>创建状态存储。</summary>
    /// <param name="stateDirectory">更新状态目录（不存在则创建）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public FileUpdateStateStore(string stateDirectory, IClock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        var full = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(full);
        _statePath = Path.Combine(full, "state.json");
        _settingsPath = Path.Combine(full, "settings.json");
        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public Task<UpdateStateSnapshot> LoadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var snapshot = ReadJson<UpdateStateSnapshot>(_statePath);
            return Task.FromResult(snapshot ?? CreateDefaultState());
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(UpdateStateSnapshot state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            WriteJson(_statePath, state);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AppendHistoryAsync(UpdateHistoryEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var current = ReadJson<UpdateStateSnapshot>(_statePath) ?? CreateDefaultState();
            var history = current.History.ToList();
            history.Add(entry);
            if (history.Count > 100)
            {
                history.RemoveRange(0, history.Count - 100);
            }

            WriteJson(_statePath, current with { History = history });
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<UpdateStateSnapshot> RecoverAsync(CancellationToken ct) => LoadAsync(ct);

    /// <inheritdoc />
    public Task<UpdateSettings> LoadSettingsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            var settings = ReadJson<UpdateSettings>(_settingsPath);
            return Task.FromResult(settings ?? new UpdateSettings());
        }
    }

    /// <inheritdoc />
    public Task SaveSettingsAsync(UpdateSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            WriteJson(_settingsPath, settings);
        }

        return Task.CompletedTask;
    }

    private static UpdateStateSnapshot CreateDefaultState() => new(
        new SemanticVersion(0, 1, 0),
        null,
        UpdateStage.Idle,
        null,
        null,
        null,
        null,
        new Dictionary<string, string>(StringComparer.Ordinal),
        [],
        []);

    private static T? ReadJson<T>(string path)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(text, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void WriteJson<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
