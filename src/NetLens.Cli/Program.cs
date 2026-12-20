namespace NetLens.Cli;

using System.Text;
using NetLens.Cli.Localization;

/// <summary>CLI 进程入口：设置控制台 UTF-8 编码、处理 Ctrl+C（首次优雅收尾、再次强制终止），委托 <see cref="CliRunner"/> 执行。</summary>
internal static class Program
{
    /// <summary>进程入口。</summary>
    public static async Task<int> Main(string[] args)
    {
        // --encoding auto 以“进程启动时终端的原本编码”为目标，必须在改成 UTF-8 之前采样。
        var autoEncoding = Console.IsOutputRedirected ? new UTF8Encoding(false) : Console.OutputEncoding;
        Console.OutputEncoding = new UTF8Encoding(false);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            if (cts.IsCancellationRequested)
            {
                // 第二次 Ctrl+C：不再拦截，交由运行时立即终止进程。
                return;
            }

            e.Cancel = true;
            cts.Cancel();
        };

        return await CliRunner.RunAsync(
            args,
            new ConsoleProxyWriter(error: false),
            new ConsoleProxyWriter(error: true),
            applyEncoding: encoding => Console.OutputEncoding = encoding,
            autoEncoding: autoEncoding,
            environmentLanguage: Environment.GetEnvironmentVariable("NETLENS_LANG"),
            ct: cts.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 动态转发到 <see cref="Console.Out"/> / <see cref="Console.Error"/> 的写入器：
    /// 设置 <see cref="Console.OutputEncoding"/> 会重建控制台写入器，若提前捕获旧 <c>Console.Out</c>，
    /// 后续 <c>--encoding gbk</c> 等切换将不会生效；每次写入时再取当前写入器即可始终使用选定编码。
    /// </summary>
    private sealed class ConsoleProxyWriter : TextWriter
    {
        private readonly bool _error;

        public ConsoleProxyWriter(bool error) => _error = error;

        public override Encoding Encoding => Target.Encoding;

        private TextWriter Target => _error ? Console.Error : Console.Out;

        public override void Write(char value) => Target.Write(value);

        public override void Write(string? value) => Target.Write(value);

        public override void WriteLine(string? value) => Target.WriteLine(value);

        public override void Flush() => Target.Flush();
    }
}
