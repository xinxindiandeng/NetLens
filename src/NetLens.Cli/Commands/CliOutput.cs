namespace NetLens.Cli.Commands;

using NetLens.Kernel.Primitives;

/// <summary>命令输出辅助：统一失败输出格式（本地化标签 + 内核结构化错误）。</summary>
internal static class CliOutput
{
    /// <summary>输出失败信息（错误行 + 可选提示行）并返回退出码 1。</summary>
    public static int Fail(CliContext ctx, ErrorInfo error)
    {
        ctx.Error.WriteLine(ctx.F("Output.ErrorLine", error.Kind, error.Code, error.Message));
        if (!string.IsNullOrWhiteSpace(error.Hint))
        {
            ctx.Error.WriteLine(ctx.F("Output.HintLine", error.Hint));
        }

        return 1;
    }

    /// <summary>输出用法错误并返回退出码 2。</summary>
    public static int Usage(CliContext ctx, string message)
    {
        ctx.Error.WriteLine(ctx.F("Output.UsagePrefix", message));
        return 2;
    }
}

/// <summary>命令行数值解析（固定不变文化，保证小数点与符号不随系统区域变化）。</summary>
internal static class CliNumbers
{
    /// <summary>解析 64 位整数。</summary>
    public static bool TryLong(string? text, out long value) =>
        long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);

    /// <summary>解析 32 位整数。</summary>
    public static bool TryInt(string? text, out int value) =>
        int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);

    /// <summary>解析有限浮点数（用于 <c>--duration</c>）。</summary>
    public static bool TryDouble(string? text, out double value) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
