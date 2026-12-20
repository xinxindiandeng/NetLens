namespace NetLens.Application.Common;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>用例执行器：统一异常分类、结果日志（APP-1001/APP-2001/APP-3001），用例本身只写业务分支。</summary>
public sealed class UseCaseRunner
{
    private const string Category = "NetLens.Application";

    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造用例执行器。</summary>
    public UseCaseRunner(ILogSink? log = null, IClock? clock = null)
    {
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>执行一个返回 <see cref="Result{T}"/> 的用例；异常转为结构化失败，取消原样抛出。</summary>
    public async Task<Result<T>> RunAsync<T>(string useCase, Func<CancellationToken, Task<Result<T>>> body, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(body);
        try
        {
            var result = await body(ct).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.UseCaseCompleted, $"用例 {useCase} 完成。", UserAction: useCase));
            }
            else
            {
                var error = result.Error!;
                var validation = error.Kind == ErrorKind.Validation;
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Warn,
                    Category,
                    validation ? LogEvents.UseCaseValidationFailed : LogEvents.UseCaseFailed,
                    $"用例 {useCase} 失败：{error.Code} {error.Message}",
                    UserAction: useCase));
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            var validation = ex.Error.Kind == ErrorKind.Validation;
            _log.Write(new LogEntry(
                _clock.UtcNow,
                validation ? LogLevel.Warn : LogLevel.Error,
                Category,
                validation ? LogEvents.UseCaseValidationFailed : LogEvents.UseCaseFailed,
                $"用例 {useCase} 失败：{ex.Code} {ex.Message}",
                ex,
                UserAction: useCase));
            return Result<T>.Failure(ex.Error);
        }
        catch (Exception ex)
        {
            var error = ErrorClassifier.Classify(ex, "app", useCase, ct.IsCancellationRequested);
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.UseCaseFailed, $"用例 {useCase} 未预期异常：{ex.Message}", ex, UserAction: useCase));
            return Result<T>.Failure(error);
        }
    }
}
