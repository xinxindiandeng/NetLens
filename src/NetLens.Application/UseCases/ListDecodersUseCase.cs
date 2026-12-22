namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Primitives;
using NetLens.Services.Toolbox;

/// <summary>用例：列出内置解码器（UI 规范 §26.4.12）。</summary>
public sealed class ListDecodersUseCase
{
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public ListDecodersUseCase(UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>执行查询。</summary>
    public Task<Result<IReadOnlyList<DecoderDto>>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync<IReadOnlyList<DecoderDto>>(
            "list-decoders",
            _ => Task.FromResult(Result<IReadOnlyList<DecoderDto>>.Success(
                [.. DecoderCatalog.All.Select(decoder => new DecoderDto(decoder.Id, decoder.Name, decoder.Description, decoder.CanEncode, decoder.CanDecode))])),
            ct);
}
