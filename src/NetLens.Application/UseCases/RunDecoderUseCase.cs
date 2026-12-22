namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Codec;

/// <summary>用例：对内置解码器执行单次解码 / 编码；输入非法返回中文原因的 Validation 失败。</summary>
public sealed class RunDecoderUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly CodecService _codecs;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="codecs">编解码服务（缺省新建内置目录实现）。</param>
    public RunDecoderUseCase(UseCaseRunner runner, CodecService? codecs = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
        _codecs = codecs ?? new CodecService();
    }

    /// <summary>执行转换。</summary>
    /// <param name="decoderId">解码器标识（见 <see cref="CodecService.ListCodecs"/>）。</param>
    /// <param name="input">输入内容。</param>
    /// <param name="encode"><c>true</c> 编码（文本 → 编码形式），<c>false</c> 解码（编码形式 → 文本）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<DecoderResultDto>> ExecuteAsync(string decoderId, string? input, bool encode, CancellationToken ct) =>
        _runner.RunAsync(
            "run-decoder",
            _ =>
            {
                try
                {
                    var output = encode
                        ? _codecs.Encode(decoderId, input ?? string.Empty)
                        : _codecs.Decode(decoderId, input ?? string.Empty);
                    return Task.FromResult(Result<DecoderResultDto>.Success(new DecoderResultDto(decoderId, encode, output)));
                }
                catch (FormatException ex)
                {
                    return Task.FromResult(Result<DecoderResultDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.decoder.invalid_input", ex.Message)));
                }
            },
            ct);
}
