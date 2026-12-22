namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Modules.Rules;
using NetLens.Modules.Storage;
using NetLens.Services.Modification;
using NetLens.Services.Recapture;

internal sealed class ModificationServiceFixture : IDisposable
{
    public ModificationServiceFixture(DateTimeOffset start, bool interceptSupported = false)
    {
        Clock = new FakeClock(start);
        Sessions = new InMemorySessionStore(Clock);
        Store = new InMemoryLineageStore(Clock);
        Controller = new InMemoryRawInterceptController(interceptSupported);
        Sender = new PacketSender(Clock);
        Engine = new ModificationEngine(Controller, Sender, Clock);
        Correlator = new RecaptureCorrelationService(new RecaptureMatcher(), Store, Sessions, Bus, Clock, Log);
        Service = new ModificationService(Engine, Controller, Store, Correlator, Sessions, Bus, Clock, Log);
    }

    public FakeClock Clock { get; }

    public CollectingLogSink Log { get; } = new();

    public TypedEventBus Bus { get; } = new();

    public InMemorySessionStore Sessions { get; }

    public InMemoryLineageStore Store { get; }

    public InMemoryRawInterceptController Controller { get; }

    public PacketSender Sender { get; }

    public ModificationEngine Engine { get; }

    public RecaptureCorrelationService Correlator { get; }

    public ModificationService Service { get; }

    public void Dispose() => Sessions.Dispose();
}
