namespace NetLens.UI;

using System.Globalization;

/// <summary>
/// 界面缩放档位与记忆：Ctrl+= 放大 / Ctrl+- 缩小 / Ctrl+0 复位。
/// 缩放通过根节点 <c>LayoutTransformControl</c> 整体作用，自绘控件（字节视图）随视觉变换一致缩放。
/// </summary>
internal static class UiZoom
{
    /// <summary>可用缩放档位（升序）。</summary>
    public static readonly IReadOnlyList<double> Levels = [0.8, 0.9, 1.0, 1.1, 1.25, 1.5];

    /// <summary>把任意缩放值归一到最近的已知档位。</summary>
    /// <param name="value">目标缩放值。</param>
    public static double Normalize(double value)
    {
        var best = Levels[0];
        var distance = double.MaxValue;
        foreach (var level in Levels)
        {
            var delta = Math.Abs(level - value);
            if (delta < distance)
            {
                best = level;
                distance = delta;
            }
        }

        return best;
    }

    /// <summary>下一档（已是最大档时保持最大）。</summary>
    /// <param name="value">当前缩放值。</param>
    public static double Next(double value)
    {
        var current = Normalize(value);
        foreach (var level in Levels)
        {
            if (level > current + 0.001)
            {
                return level;
            }
        }

        return Levels[^1];
    }

    /// <summary>上一档（已是最小档时保持最小）。</summary>
    /// <param name="value">当前缩放值。</param>
    public static double Prev(double value)
    {
        var current = Normalize(value);
        for (var i = Levels.Count - 1; i >= 0; i--)
        {
            if (Levels[i] < current - 0.001)
            {
                return Levels[i];
            }
        }

        return Levels[0];
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetLens",
        "ui-zoom.txt");

    /// <summary>读取记忆的缩放档位；缺失或损坏回 <c>1.0</c>。</summary>
    public static double Load()
    {
        try
        {
            var path = FilePath;
            return File.Exists(path) && double.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var zoom)
                ? Normalize(zoom)
                : 1.0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 1.0;
        }
    }

    /// <summary>记忆缩放档位（落盘失败不影响本次运行）。</summary>
    /// <param name="zoom">缩放值。</param>
    public static void Save(double zoom)
    {
        try
        {
            var path = FilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, Normalize(zoom).ToString("0.##", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 偏好落盘失败只影响下次启动的初始档位。
        }
    }
}
