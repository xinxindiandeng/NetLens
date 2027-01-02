namespace NetLens.UI;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Input;

/// <summary>一条可改键的全局命令（Id 稳定：落盘与冲突检测按 Id 对齐）。</summary>
/// <param name="Id">命令标识（落盘键）。</param>
/// <param name="Key">默认按键。</param>
/// <param name="Modifiers">默认修饰键。</param>
/// <param name="Label">展示名（配置中心「快捷键」行）。</param>
internal sealed record UiShortcutDefinition(string Id, Key Key, KeyModifiers Modifiers, string Label);

/// <summary>落盘的一条改键覆盖（Key / KeyModifiers 按枚举名序列化，读取无需字符串解析）。</summary>
/// <param name="Key">按键。</param>
/// <param name="Modifiers">修饰键。</param>
internal sealed record UiShortcutOverride(Key Key, KeyModifiers Modifiers);

/// <summary>
/// 快捷键默认表 + 改键记忆（F284）：覆盖写入 <c>%LocalAppData%\NetLens\ui-shortcuts.json</c>，
/// 主窗口每次按键按当前映射分发，改键即时生效；冲突与非法组合在设置时拒绝，不静默覆盖。
/// </summary>
internal static class UiShortcutMap
{
    /// <summary>可改键的全局命令（顺序即配置中心展示顺序）。</summary>
    public static readonly IReadOnlyList<UiShortcutDefinition> Defaults =
    [
        new("sessions.import", Key.O, KeyModifiers.Control, "会话管理·导入"),
        new("sessions.export", Key.E, KeyModifiers.Control, "会话·导出"),
        new("page.refresh", Key.F5, KeyModifiers.None, "当前页刷新"),
        new("flow.follow", Key.F, KeyModifiers.Control | KeyModifiers.Shift, "追踪流"),
        new("command.palette", Key.K, KeyModifiers.Control, "命令面板"),
        new("zoom.in", Key.OemPlus, KeyModifiers.Control, "界面·放大"),
        new("zoom.out", Key.OemMinus, KeyModifiers.Control, "界面·缩小"),
        new("zoom.reset", Key.D0, KeyModifiers.Control, "界面·复位缩放"),
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly Dictionary<string, UiShortcutOverride> Overrides = new(StringComparer.Ordinal);
    private static bool _loaded;

    /// <summary>覆盖文件路径（测试可替换为临时文件）。</summary>
    internal static string StoragePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetLens",
        "ui-shortcuts.json");

    /// <summary>手势文本（<c>Ctrl+Shift+F</c> 形式）。</summary>
    /// <param name="key">按键。</param>
    /// <param name="modifiers">修饰键。</param>
    public static string Format(Key key, KeyModifiers modifiers)
    {
        var text = new StringBuilder();
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            text.Append("Ctrl+");
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            text.Append("Shift+");
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            text.Append("Alt+");
        }

        text.Append(KeyName(key));
        return text.ToString();
    }

    /// <summary>取某条命令当前生效的按键与修饰键（无覆盖时用默认）。</summary>
    /// <param name="definition">命令定义。</param>
    public static (Key Key, KeyModifiers Modifiers) Resolve(UiShortcutDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        EnsureLoaded();
        return Overrides.TryGetValue(definition.Id, out var item) ? (item.Key, item.Modifiers) : (definition.Key, definition.Modifiers);
    }

    /// <summary>取某条命令当前生效的手势文本；未登记的 Id 返回空串。</summary>
    /// <param name="id">命令标识。</param>
    public static string GestureOf(string id)
    {
        var definition = Defaults.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (definition is null)
        {
            return string.Empty;
        }

        var (key, modifiers) = Resolve(definition);
        return Format(key, modifiers);
    }

    /// <summary>某条命令是否已被改键（用于「恢复默认」置灰）。</summary>
    /// <param name="id">命令标识。</param>
    public static bool IsCustomized(string id)
    {
        EnsureLoaded();
        return Overrides.ContainsKey(id);
    }

    /// <summary>
    /// 设置一条改键并落盘；无修饰键的字母 / 数字键、Esc、与其它命令重复的手势一律拒绝并给出中文原因。
    /// </summary>
    /// <param name="id">命令标识。</param>
    /// <param name="key">按键。</param>
    /// <param name="modifiers">修饰键。</param>
    /// <param name="error">失败原因（中文）。</param>
    public static bool TrySet(string id, Key key, KeyModifiers modifiers, out string? error)
    {
        error = null;
        var definition = Defaults.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
        if (definition is null)
        {
            error = $"未登记的快捷键：{id}。";
            return false;
        }

        if (key == Key.Escape)
        {
            error = "Esc 是系统级取消键，不能绑定为命令快捷键。";
            return false;
        }

        if (modifiers == KeyModifiers.None && !IsFunctionKey(key))
        {
            error = "无修饰键的字母 / 数字 / 符号键会抢占输入框，请加 Ctrl / Shift / Alt，或改用 F1–F12。";
            return false;
        }

        EnsureLoaded();
        foreach (var other in Defaults)
        {
            if (string.Equals(other.Id, id, StringComparison.Ordinal))
            {
                continue;
            }

            var (otherKey, otherModifiers) = Resolve(other);
            if (otherKey == key && otherModifiers == modifiers)
            {
                error = $"该手势已被「{other.Label}」占用：{Format(key, modifiers)}。";
                return false;
            }
        }

        Overrides[id] = new UiShortcutOverride(key, modifiers);
        Save();
        return true;
    }

    /// <summary>恢复一条命令的默认手势并落盘。</summary>
    /// <param name="id">命令标识。</param>
    public static void Reset(string id)
    {
        EnsureLoaded();
        if (Overrides.Remove(id))
        {
            Save();
        }
    }

    /// <summary>恢复全部默认手势并落盘。</summary>
    public static void ResetAll()
    {
        EnsureLoaded();
        if (Overrides.Count == 0)
        {
            return;
        }

        Overrides.Clear();
        Save();
    }

    /// <summary>当前覆盖后的手势冲突（同一手势被多条命令占用；设置时已拦截，此处兜底旧文件）。</summary>
    public static IReadOnlyList<string> Conflicts()
    {
        EnsureLoaded();
        return
        [
            .. Defaults
                .GroupBy(item => Resolve(item))
                .Where(group => group.Count() > 1)
                .Select(group => $"{Format(group.Key.Key, group.Key.Modifiers)}：{string.Join(" / ", group.Select(item => item.Label))}"),
        ];
    }

    /// <summary>从 <see cref="StoragePath"/> 重新读取覆盖（文件缺失或损坏回退默认，不抛异常）。</summary>
    internal static void Reload()
    {
        _loaded = true;
        Overrides.Clear();
        try
        {
            if (!File.Exists(StoragePath))
            {
                return;
            }

            var stored = JsonSerializer.Deserialize<Dictionary<string, UiShortcutOverride>>(File.ReadAllText(StoragePath), JsonOptions);
            if (stored is null)
            {
                return;
            }

            foreach (var (id, item) in stored)
            {
                if (item is not null && Defaults.Any(definition => string.Equals(definition.Id, id, StringComparison.Ordinal)))
                {
                    Overrides[id] = item;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // 记忆文件损坏时按默认表启动，不覆盖原文件。
        }
    }

    private static void EnsureLoaded()
    {
        if (!_loaded)
        {
            Reload();
        }
    }

    private static void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(StoragePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                StoragePath,
                JsonSerializer.Serialize(Overrides, JsonOptions),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 落盘失败只影响下次启动，本次运行的改键仍然生效。
        }
    }

    private static bool IsFunctionKey(Key key) => key is >= Key.F1 and <= Key.F24;

    private static string KeyName(Key key) => key switch
    {
        Key.OemPlus => "=",
        Key.OemMinus => "-",
        Key.Escape => "Esc",
        >= Key.D0 and <= Key.D9 => ((int)key - (int)Key.D0).ToString(CultureInfo.InvariantCulture),
        _ => key.ToString(),
    };
}
