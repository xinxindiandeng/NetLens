namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.UseCases;
using NetLens.Cli.Parsing;

/// <summary>命令 <c>cert</c>：查看根 CA 状态，<c>--install</c> 安装到系统信任库，<c>--export</c> 导出 PEM（HTTPS 解密前提）。</summary>
internal sealed class CertCommand
{
    private readonly EnsureCertificateUseCase _useCase;

    public CertCommand(EnsureCertificateUseCase useCase)
    {
        _useCase = useCase;
    }

    public async Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var install = invocation.Flag("--install");
        var machineScope = invocation.Flag("--machine");
        var export = invocation.GetOption("--export");
        if (machineScope && !install)
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.RequiresOption", "--machine", "--install"));
        }

        if (install && export is { Length: > 0 })
        {
            return CliOutput.Usage(ctx, ctx.F("Validation.Conflict", "--install", "--export"));
        }

        var result = await _useCase.ExecuteAsync(install, machineScope, export, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var status = result.Value!;
        ctx.Output.WriteLine(ctx.F("Out.Cert.Subject", status.Subject ?? "-"));
        ctx.Output.WriteLine(ctx.F("Out.Cert.Thumbprint", status.Thumbprint ?? "-"));
        ctx.Output.WriteLine(ctx.F(
            "Out.Cert.Validity",
            status.NotBefore?.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-",
            status.NotAfter?.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-"));
        ctx.Output.WriteLine(ctx.T(status.Trusted ? "Out.Cert.Trusted" : "Out.Cert.Untrusted"));
        if (status.ExportPath is { Length: > 0 } exportPath)
        {
            ctx.Output.WriteLine(ctx.F("Out.Cert.Exported", exportPath));
        }

        if (status.Warning is { Length: > 0 } warning)
        {
            ctx.Output.WriteLine(ctx.F("Out.Cert.Warning", warning));
        }

        return 0;
    }
}
