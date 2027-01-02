namespace NetLens.UI.Tests;

using Avalonia.Input;
using NetLens.UI;
using Xunit;

/// <summary>快捷键改键（F284）：手势文本、非法组合 / 冲突拒绝、覆盖落盘与恢复默认。</summary>
public sealed class UiShortcutMapTests
{
    [Fact]
    public void Format_UsesReadableNamesForDigitsAndSymbols()
    {
        Assert.Equal("Ctrl+Shift+F", UiShortcutMap.Format(Key.F, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal("Ctrl+=", UiShortcutMap.Format(Key.OemPlus, KeyModifiers.Control));
        Assert.Equal("Ctrl+-", UiShortcutMap.Format(Key.OemMinus, KeyModifiers.Control));
        Assert.Equal("Ctrl+0", UiShortcutMap.Format(Key.D0, KeyModifiers.Control));
        Assert.Equal("F5", UiShortcutMap.Format(Key.F5, KeyModifiers.None));
        Assert.Equal("Esc", UiShortcutMap.Format(Key.Escape, KeyModifiers.None));
    }

    [Fact]
    public void TrySet_RejectsEscapeBareLettersAndConflicts()
    {
        using var dir = new TempDir();
        UsePath(dir);
        var refresh = UiShortcutMap.Defaults.First(item => item.Id == "page.refresh");

        Assert.False(UiShortcutMap.TrySet("page.refresh", Key.Escape, KeyModifiers.None, out var escError));
        Assert.Contains("Esc", escError!, StringComparison.Ordinal);

        Assert.False(UiShortcutMap.TrySet("page.refresh", Key.A, KeyModifiers.None, out var bareError));
        Assert.Contains("F1–F12", bareError!, StringComparison.Ordinal);

        // 与「命令面板 Ctrl+K」重复 → 拒绝
        Assert.False(UiShortcutMap.TrySet("page.refresh", Key.K, KeyModifiers.Control, out var conflictError));
        Assert.Contains("命令面板", conflictError!, StringComparison.Ordinal);
        Assert.Equal("F5", UiShortcutMap.GestureOf(refresh.Id));

        Assert.True(UiShortcutMap.TrySet("page.refresh", Key.F9, KeyModifiers.None, out var error));
        Assert.Null(error);
        Assert.Equal("F9", UiShortcutMap.GestureOf("page.refresh"));
        Assert.True(UiShortcutMap.IsCustomized("page.refresh"));
    }

    [Fact]
    public void Overrides_SurviveReload_AndResetRestoresDefaults()
    {
        using var dir = new TempDir();
        UsePath(dir);

        Assert.True(UiShortcutMap.TrySet("zoom.in", Key.F10, KeyModifiers.None, out _));
        Assert.True(UiShortcutMap.TrySet("command.palette", Key.P, KeyModifiers.Control | KeyModifiers.Shift, out _));
        Assert.True(File.Exists(UiShortcutMap.StoragePath));

        // 重新读盘（模拟重启）
        UiShortcutMap.Reload();
        Assert.Equal("F10", UiShortcutMap.GestureOf("zoom.in"));
        Assert.Equal("Ctrl+Shift+P", UiShortcutMap.GestureOf("command.palette"));

        UiShortcutMap.Reset("zoom.in");
        Assert.Equal("Ctrl+=", UiShortcutMap.GestureOf("zoom.in"));
        Assert.False(UiShortcutMap.IsCustomized("zoom.in"));
        Assert.True(UiShortcutMap.IsCustomized("command.palette"));

        UiShortcutMap.ResetAll();
        UiShortcutMap.Reload();
        Assert.Empty(UiShortcutMap.Conflicts());
        foreach (var definition in UiShortcutMap.Defaults)
        {
            Assert.Equal(UiShortcutMap.Format(definition.Key, definition.Modifiers), UiShortcutMap.GestureOf(definition.Id));
        }
    }

    private static void UsePath(TempDir dir)
    {
        UiShortcutMap.StoragePath = Path.Combine(dir.Path, "ui-shortcuts.json");
        UiShortcutMap.Reload();
    }

    private sealed class TempDir : IDisposable
    {
        public TempDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-shortcut-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
                // 忽略清理失败。
            }
        }
    }
}
