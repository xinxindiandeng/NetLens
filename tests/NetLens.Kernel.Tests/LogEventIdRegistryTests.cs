namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Errors;
using Xunit;

public sealed class LogEventIdRegistryTests
{
    [Fact]
    public void Validate_AllRegisteredEventsPassFormatAndUniqueness()
    {
        var errors = LogEventIdRegistry.Validate();
        Assert.Empty(errors);
    }

    [Fact]
    public void All_ContainsKnownEventCodes()
    {
        Assert.True(LogEventIdRegistry.TryGet(LogEvents.UseCaseCompleted, out var descriptor));
        Assert.Equal("APP", descriptor!.Prefix);
        Assert.Equal(LogLevel.Info, descriptor.Level);
        Assert.NotEmpty(LogEventIdRegistry.ByPrefix("DIS"));
    }
}
