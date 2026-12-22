namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Primitives;
using NetLens.Services.Codec;

/// <summary>用例：列出内置解码器（UI 规范 §26.4.12）。</summary>
public sealed class ListDecodersUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly CodecService _codecs;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="codecs">编解码服务（缺省新建内置目录实现）。</param>
    public ListDecodersUseCase(UseCaseRunner runner, CodecService? codecs = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
        _codecs = codecs ?? new CodecService();
    }

    /// <summary>执行查询。</summary>
    public Task<Result<IReadOnlyList<DecoderDto>>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync<IReadOnlyList<DecoderDto>>(
            "list-decoders",
            _ => Task.FromResult(Result<IReadOnlyList<DecoderDto>>.Success(
                [.. _codecs.ListCodecs().Select(decoder => new DecoderDto(decoder.Id, decoder.Name, decoder.Description, decoder.CanEncode, decoder.CanDecode))])),
            ct);
}
