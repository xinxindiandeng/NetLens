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
        Breakpoints = new BreakpointManager(clock: Clock, log: Log);
        Rules = new InMemoryRuleStore();
        Rewrite = new RewriteEngine(Rules, Clock);
        Replay = new RecordingReplayEngine(Clock);
        Engine = new ModificationEngine(Controller, Sender, Clock, breakpoints: Breakpoints, rewrite: Rewrite, replay: Replay);
        Correlator = new RecaptureCorrelationService(new RecaptureMatcher(), Store, Sessions, Bus, Clock, Log);
        Service = new ModificationService(Engine, Controller, Store, Correlator, Sessions, Bus, Clock, Log, breakpoints: Breakpoints);
    }

    public FakeClock Clock { get; }

    public CollectingLogSink Log { get; } = new();

    public TypedEventBus Bus { get; } = new();

    public InMemorySessionStore Sessions { get; }

    public InMemoryLineageStore Store { get; }

    public InMemoryRawInterceptController Controller { get; }

    public PacketSender Sender { get; }

    public BreakpointManager Breakpoints { get; }

    public InMemoryRuleStore Rules { get; }

    public RewriteEngine Rewrite { get; }

    public RecordingReplayEngine Replay { get; }

    public ModificationEngine Engine { get; }

    public RecaptureCorrelationService Correlator { get; }

    public ModificationService Service { get; }

    public void Dispose() => Sessions.Dispose();
}
