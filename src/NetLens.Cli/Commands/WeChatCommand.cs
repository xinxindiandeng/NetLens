namespace NetLens.Cli.Commands;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Cli.Formatting;
using NetLens.Cli.Parsing;
using NetLens.Kernel.WeChat;

/// <summary>
/// 命令 <c>wx</c>：微信与小程序包管理（合规授权 → 导入 → 解包 → 查看文件 → 删除）。
/// 未确认授权前所有读取/写入均被服务门禁拒绝（<c>WX-2005</c>）；只读解包，不重打包。
/// </summary>
internal sealed class WeChatCommand
{
    private const string Actions = "status, consent, list, import, unpack, delete, files, cat";
    private const int DefaultMaxReadBytes = 1024 * 1024;
    private const int MaxReadBytes = 4 * 1024 * 1024;
    private const int MaxUnpackedSummary = 2000;

    private readonly ManageWeChatConsentUseCase _consent;
    private readonly ListMiniProgramPackagesUseCase _list;
    private readonly ImportMiniProgramPackageUseCase _import;
    private readonly UnpackMiniProgramPackageUseCase _unpack;
    private readonly DeleteMiniProgramPackageUseCase _delete;
    private readonly ListMiniProgramFilesUseCase _files;
    private readonly ReadMiniProgramFileUseCase _readFile;

    public WeChatCommand(
        ManageWeChatConsentUseCase consent,
        ListMiniProgramPackagesUseCase list,
        ImportMiniProgramPackageUseCase import,
        UnpackMiniProgramPackageUseCase unpack,
        DeleteMiniProgramPackageUseCase delete,
        ListMiniProgramFilesUseCase files,
        ReadMiniProgramFileUseCase readFile)
    {
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(unpack);
        ArgumentNullException.ThrowIfNull(delete);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(readFile);
        _consent = consent;
        _list = list;
        _import = import;
        _unpack = unpack;
        _delete = delete;
        _files = files;
        _readFile = readFile;
    }

    public Task<int> RunAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var action = invocation.Positionals.Count > 0 ? invocation.Positionals[0].ToLowerInvariant() : string.Empty;
        var target = invocation.Positionals.Count > 1 ? invocation.Positionals[1] : null;
        return action switch
        {
            "status" => StatusAsync(ctx, ct),
            "consent" => ConsentAsync(invocation, ctx, ct),
            "list" => ListAsync(ctx, ct),
            "import" => ImportAsync(target, invocation, ctx, ct),
            "unpack" => UnpackAsync(target, invocation, ctx, ct),
            "delete" => DeleteAsync(target, ctx, ct),
            "files" => FilesAsync(target, ctx, ct),
            "cat" => CatAsync(target, invocation, ctx, ct),
            _ => Task.FromResult(CliOutput.Usage(ctx, ctx.F("Validation.ChoiceOption", "action", Actions))),
        };
    }

    private static bool RequireTarget(string? target, CliContext ctx)
    {
        if (!string.IsNullOrWhiteSpace(target))
        {
            return true;
        }

        CliOutput.Usage(ctx, ctx.F("Parse.MissingArgument", "target"));
        return false;
    }

    private async Task<int> StatusAsync(CliContext ctx, CancellationToken ct)
    {
        var consent = await _consent.GetStatusAsync(ct).ConfigureAwait(false);
        if (!consent.IsSuccess || consent.Value is null)
        {
            return CliOutput.Fail(ctx, consent.Error!);
        }

        if (!consent.Value.Accepted)
        {
            ctx.Output.WriteLine(ctx.T("Out.WeChat.StatusPending"));
            return 0;
        }

        ctx.Output.WriteLine(ctx.T("Out.WeChat.StatusAccepted"));
        var list = await _list.ExecuteAsync(ct).ConfigureAwait(false);
        if (!list.IsSuccess || list.Value is null)
        {
            return CliOutput.Fail(ctx, list.Error!);
        }

        var unpacked = list.Value.Count(package => package.Status == MiniProgramPackageStatus.Unpacked);
        ctx.Output.WriteLine(ctx.F("Out.WeChat.StatusCount", list.Value.Count, unpacked));
        return 0;
    }

    private async Task<int> ConsentAsync(CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        var result = invocation.Flag("--revoke")
            ? await _consent.RevokeAsync(ct).ConfigureAwait(false)
            : await _consent.AcceptAsync(ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        ctx.Output.WriteLine(ctx.T(result.Value.Accepted ? "Out.WeChat.ConsentAccepted" : "Out.WeChat.ConsentRevoked"));
        return 0;
    }

    private async Task<int> ListAsync(CliContext ctx, CancellationToken ct)
    {
        var result = await _list.ExecuteAsync(ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var items = result.Value;
        if (items.Count == 0)
        {
            ctx.Output.WriteLine(ctx.T("Out.WeChat.ListEmpty"));
            return 0;
        }

        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Id"))
            .AddColumn(ctx.T("Hdr.Name"))
            .AddColumn(ctx.T("Hdr.Format"))
            .AddColumn(ctx.T("Hdr.State"))
            .AddColumn(ctx.T("Hdr.AppId"))
            .AddColumn(ctx.T("Hdr.Bytes"), rightAlign: true)
            .AddColumn(ctx.T("Hdr.ErrorCode"));
        foreach (var item in items)
        {
            table.AddRow(
                item.Id,
                item.DisplayName,
                item.Format,
                item.Status,
                item.AppId ?? "-",
                item.SizeBytes.ToString(CultureInfo.InvariantCulture),
                item.ErrorCode ?? "-");
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.WeChat.ListFooter", items.Count));
        return 0;
    }

    private async Task<int> ImportAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, ctx))
        {
            return 2;
        }

        var result = await _import.ExecuteAsync(target, invocation.GetOption("--appid"), ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var package = result.Value;
        ctx.Output.WriteLine(ctx.F("Out.WeChat.Imported", package.Id, package.DisplayName, package.Format, package.Status));
        return 0;
    }

    private async Task<int> UnpackAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, ctx))
        {
            return 2;
        }

        var overwrite = invocation.Flag("--overwrite");
        var result = await _unpack.ExecuteAsync(target!, invocation.GetOption("--appid"), overwrite, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var unpacked = result.Value;
        var decrypted = ctx.T(unpacked.Decrypted ? "Out.WeChat.Yes" : "Out.WeChat.No");
        ctx.Output.WriteLine(ctx.F("Out.WeChat.Unpacked", unpacked.PackageId, unpacked.FileCount, unpacked.TotalBytes, decrypted, unpacked.OutputDir));
        ctx.Output.WriteLine(ctx.F("Out.WeChat.Manifest", unpacked.ManifestPath));
        for (var i = 0; i < unpacked.Warnings.Count && i < MaxUnpackedSummary; i++)
        {
            ctx.Output.WriteLine(ctx.F("Out.WeChat.Warning", unpacked.Warnings[i]));
        }

        return 0;
    }

    private async Task<int> DeleteAsync(string? target, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, ctx))
        {
            return 2;
        }

        var result = await _delete.ExecuteAsync(target!, ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        ctx.Output.WriteLine(ctx.F("Out.WeChat.Deleted", target));
        return 0;
    }

    private async Task<int> FilesAsync(string? target, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, ctx))
        {
            return 2;
        }

        var result = await _files.ExecuteAsync(target!, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var files = result.Value;
        var table = new CliTable()
            .AddColumn(ctx.T("Hdr.Path"))
            .AddColumn(ctx.T("Hdr.Type"))
            .AddColumn(ctx.T("Hdr.Bytes"), rightAlign: true);
        foreach (var file in files)
        {
            table.AddRow(file.Path, file.Kind, file.Size.ToString(CultureInfo.InvariantCulture));
        }

        table.Print(ctx.Output);
        ctx.Output.WriteLine(ctx.F("Out.WeChat.FilesFooter", files.Count));
        return 0;
    }

    private async Task<int> CatAsync(string? target, CliInvocation invocation, CliContext ctx, CancellationToken ct)
    {
        if (!RequireTarget(target, ctx))
        {
            return 2;
        }

        var file = invocation.GetOption("--file");
        if (string.IsNullOrWhiteSpace(file))
        {
            return CliOutput.Usage(ctx, ctx.T("Validation.WeChat.FileRequired"));
        }

        var maxBytes = DefaultMaxReadBytes;
        if (invocation.GetOption("--max") is { } maxText)
        {
            if (!CliNumbers.TryInt(maxText, out maxBytes) || maxBytes <= 0)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.PositiveIntegerOption", "--max"));
            }

            if (maxBytes > MaxReadBytes)
            {
                return CliOutput.Usage(ctx, ctx.F("Validation.RangeOption", "--max", 1, MaxReadBytes));
            }
        }

        var result = await _readFile.ExecuteAsync(target!, file, maxBytes, ct).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            return CliOutput.Fail(ctx, result.Error!);
        }

        var content = result.Value;
        if (!content.IsText)
        {
            ctx.Output.WriteLine(ctx.F("Out.WeChat.FileBinary", content.Path, content.SizeBytes));
            return 0;
        }

        ctx.Output.Write(content.Text);
        if (content.Text.Length == 0 || !content.Text.EndsWith('\n'))
        {
            ctx.Output.WriteLine();
        }

        if (content.Truncated)
        {
            ctx.Output.WriteLine(ctx.F("Out.WeChat.FileTruncated", content.Text.Length));
        }

        return 0;
    }
}
