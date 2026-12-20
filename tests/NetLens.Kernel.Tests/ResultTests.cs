namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ResultTests
{
    [Fact]
    public void Success_CarriesValue_AndErrorIsNull()
    {
        var result = Result<int>.Success(42);
        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Failure_CarriesError_AndMapPassesThrough()
    {
        var error = new ErrorInfo(ErrorKind.Validation, "test.invalid", "bad");
        var result = Result<int>.Failure(error);
        Assert.False(result.IsSuccess);
        Assert.Equal(error, result.Error);

        var mapped = result.Map(v => v * 2);
        Assert.False(mapped.IsSuccess);
        Assert.Equal(error, mapped.Error);
    }

    [Fact]
    public void Match_DispatchesByOutcome()
    {
        var ok = Result<string>.Success("ok").Match(v => v.Length, _ => -1);
        var fail = Result<string>.Failure(new ErrorInfo(ErrorKind.Internal, "test.fail", "x")).Match(v => v.Length, _ => -1);
        Assert.Equal(2, ok);
        Assert.Equal(-1, fail);
    }

    [Fact]
    public void NonGenericResult_OkAndFail()
    {
        Assert.True(Result.Ok().IsSuccess);
        Assert.False(Result.Fail(new ErrorInfo(ErrorKind.NotFound, "test.none", "x")).IsSuccess);
    }
}
