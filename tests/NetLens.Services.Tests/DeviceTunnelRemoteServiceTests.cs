namespace NetLens.Services.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.DeviceBridge;
using NetLens.Modules.Remote;
using NetLens.Modules.Tunnel;
using NetLens.Services.Device;
using NetLens.Services.Remote;
using NetLens.Services.Tunnel;
using Xunit;

/// <summary>设备 / 隧道 / 远程三服务及底层模块（M10 / M11 / M12）的行为测试。</summary>
public sealed class DeviceTunnelRemoteServiceTests
{
    [Fact]
    public async Task CertificatePortalService_StartsBuildsBundlesAndStops()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 27, 1, 2, 3, TimeSpan.Zero));
        var portal = new CertificatePortalService(clock);

        var info = portal.Start(new PortalOptions(Port: 18080, BindLan: false, HostName: "portal.test"));
        Assert.True(info.Running);
        Assert.Equal("portal.test", info.HostName);
        Assert.Equal(18080, info.Port);
        Assert.Equal("http://127.0.0.1:18080/", info.BaseUrl);
        Assert.Single(info.Endpoints);
        Assert.Equal("127.0.0.1", info.Endpoints[0].Address);
        Assert.Contains(DevicePlatform.Ios, info.SupportedPlatforms);
        Assert.Contains(DevicePlatform.Android, info.SupportedPlatforms);
        Assert.Contains("尚未接入", info.Note);
        Assert.True(portal.IsRunning);
        Assert.Equal("http://127.0.0.1:18080/install/ios", portal.BuildInstallUrl(DevicePlatform.Ios));

        var ios = await portal.BuildBundleAsync(DevicePlatform.Ios, ct: Ct);
        Assert.Equal("netlens-ca.mobileconfig", ios.FileName);
        Assert.Equal("application/x-apple-aspen-config", ios.MediaType);
        var text = System.Text.Encoding.UTF8.GetString(ios.Content);
        Assert.Contains("platform=ios", text);
        Assert.Contains("portal=http://127.0.0.1:18080/", text);
        Assert.Contains("未签名", text);

        var android = await portal.BuildBundleAsync(DevicePlatform.Android, ct: Ct);
        Assert.Equal("netlens-setup-android.txt", android.FileName);
        Assert.Equal("text/plain", android.MediaType);

        var previous = portal.Stop();
        Assert.NotNull(previous);
        Assert.False(portal.IsRunning);
        Assert.Throws<InvalidOperationException>(() => portal.BuildInstallUrl(DevicePlatform.Android));

        var automatic = portal.Start(new PortalOptions(BindLan: false));
        Assert.Equal(LanAddressSelector.DefaultPortalPort, automatic.Port);
        Assert.Throws<ArgumentOutOfRangeException>(() => portal.Start(new PortalOptions(Port: 70000)));
    }

    [Fact]
    public async Task AdbClient_ParsesDevices_AndPassesArgumentsWithoutShell()
    {
        var calls = new List<IReadOnlyList<string>>();
        var client = new AdbClient(runner: (args, _, _) =>
        {
            calls.Add(args);
            if (args.Count > 0 && args[0] == "devices")
            {
                return Task.FromResult(new AdbCommandResult(0, "List of devices attached\nemulator-5554 device product:sdk_gphone model:Pixel_7 device:emu64\nABC123 offline\n", string.Empty));
            }

            if (args.Contains("shell"))
            {
                return Task.FromResult(new AdbCommandResult(0, "ok\n", string.Empty));
            }

            return Task.FromResult(new AdbCommandResult(0, string.Empty, string.Empty));
        });

        var devices = await client.DevicesAsync(ct: Ct);
        Assert.Equal(2, devices.Count);
        Assert.Equal("emulator-5554", devices[0].Serial);
        Assert.Equal("device", devices[0].State);
        Assert.Equal("Pixel_7", devices[0].Model);
        Assert.Equal("ABC123", devices[1].Serial);
        Assert.Equal("offline", devices[1].State);
        Assert.Null(devices[1].Model);

        var reverse = await client.ReverseAsync("ABC123", 8888, 8888, ct: Ct);
        Assert.True(reverse.Succeeded);
        Assert.Equal(["reverse", "tcp:8888", "tcp:8888"], calls[^1].Skip(2).ToArray());

        var shell = await client.ShellAsync("ABC123", "settings put global http_proxy 10.0.0.1:8888", ct: Ct);
        Assert.Equal("ok", shell);
        Assert.Equal(["-s", "ABC123", "shell", "settings put global http_proxy 10.0.0.1:8888"], calls[^1].ToArray());

        await Assert.ThrowsAsync<ArgumentException>(() => client.ShellAsync(" ", "settings get global http_proxy", ct: Ct));
    }

    [Fact]
    public async Task AdbDeviceManager_EnablesAndRestoresProxy_AndReportsFailures()
    {
        var log = new CollectingLogSink();
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        var calls = new List<IReadOnlyList<string>>();
        var fail = false;
        var client = new AdbClient(runner: (args, _, _) =>
        {
            calls.Add(args);
            if (fail)
            {
                return Task.FromResult(new AdbCommandResult(1, string.Empty, "error: device offline"));
            }

            if (args.Count >= 4 && args[2] == "shell")
            {
                string[] words = args.Count == 4 && args[3].Contains(' ')
                    ? args[3].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    : [.. args.Skip(3)];
                if (words.Length >= 4 && words[0] == "settings" && words[2] == "global")
                {
                    var key = words[3];
                    if (words[1] == "get")
                    {
                        return Task.FromResult(new AdbCommandResult(0, (state.TryGetValue(key, out var value) ? value : "null") + "\n", string.Empty));
                    }

                    if (words[1] == "put" && words.Length >= 5)
                    {
                        state[key] = words[4];
                        return Task.FromResult(new AdbCommandResult(0, string.Empty, string.Empty));
                    }
                }
            }

            return Task.FromResult(new AdbCommandResult(0, string.Empty, string.Empty));
        });
        var manager = new AdbDeviceManager(client, log);

        var reverse = await manager.EnableProxyAsync("emulator-5554", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 8888), ct: Ct);
        Assert.True(reverse.Supported);
        Assert.NotNull(reverse.Setup);
        Assert.True(reverse.Setup!.Enabled);
        Assert.Equal(AdbProxyMode.ReverseTcp, reverse.Setup.Mode);
        Assert.Single(manager.ActiveSetups);
        Assert.True(await manager.RestoreProxyAsync("emulator-5554", ct: Ct));
        Assert.False(await manager.RestoreProxyAsync("emulator-5554", ct: Ct));
        Assert.Equal(["reverse", "--remove", "tcp:8888"], calls[^1].Skip(2).ToArray());

        var global = await manager.EnableProxyAsync("emulator-5554", new AdbProxyOptions(AdbProxyMode.GlobalSetting, "10.0.0.5", 8889), ct: Ct);
        Assert.True(global.Supported);
        Assert.Null(global.Setup!.Previous);
        Assert.Equal("10.0.0.5:8889", await manager.QueryProxyAsync("emulator-5554", ct: Ct));
        Assert.True(await manager.RestoreProxyAsync("emulator-5554", ct: Ct));
        Assert.Equal(":0", state["http_proxy"]);

        fail = true;
        var failed = await manager.EnableProxyAsync("emulator-5554", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 8888), ct: Ct);
        Assert.False(failed.Supported);
        Assert.Contains("device offline", failed.Reason);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.AdbCommandFailed);
        Assert.False(await manager.PushCertificateAsync("emulator-5554", "ca.pem", ct: Ct));
        Assert.Equal(["push", "ca.pem", "/sdcard/Download/netlens-ca.pem"], calls[^1].Skip(2).ToArray());

        await Assert.ThrowsAsync<ArgumentException>(() => manager.EnableProxyAsync(" ", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 8888), ct: Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => manager.EnableProxyAsync("emulator-5554", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 0), ct: Ct));
    }

    [Fact]
    public void DeviceRegistryService_EnforcesLimitUpdateAndOnline()
    {
        var registry = new DeviceRegistryService(maxDevices: 2);
        var now = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var first = new DeviceEntry(Guid.NewGuid(), "Pixel 9", DevicePlatform.Android, "pixel9", "10.0.0.2", true, now);
        var second = new DeviceEntry(Guid.NewGuid(), "iPhone 17", DevicePlatform.Ios, null, null, false, now);
        var third = new DeviceEntry(Guid.NewGuid(), "iPad", DevicePlatform.Ios, "ipad", null, false, now);

        Assert.True(registry.Register(first).IsSuccess);
        Assert.True(registry.Register(second).IsSuccess);
        Assert.Equal(2, registry.Count);

        var full = registry.Register(third);
        Assert.False(full.IsSuccess);
        Assert.Equal("device.registry_limit", full.Error!.Code);

        var invalid = registry.Register(first with { Name = " " });
        Assert.False(invalid.IsSuccess);
        Assert.Equal("device.invalid_name", invalid.Error!.Code);

        var missing = registry.Update(third);
        Assert.False(missing.IsSuccess);
        Assert.Equal("device.not_found", missing.Error!.Code);

        Assert.True(registry.SetOnline(first.Id, false, now.AddMinutes(1)));
        Assert.True(registry.TryGet(first.Id, out var found));
        Assert.False(found!.Online);
        Assert.Equal(now.AddMinutes(1), found.LastSeen);

        Assert.True(registry.Remove(first.Id));
        Assert.False(registry.Remove(first.Id));
        Assert.True(registry.Register(third).IsSuccess);
        Assert.Equal(2, registry.All.Count);
        Assert.True(registry.Update(third with { Model = "ipad-pro" }).IsSuccess);
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new DeviceRegistryService(0));
    }

    [Fact]
    public async Task DeviceService_OrchestratesPairingPortalAndAdb()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 27, 2, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var pairing = new DevicePairingService(clock, new PairingOptions(TokenLifetime: TimeSpan.FromMinutes(5)), portalPort: 17325);
        var portal = new CertificatePortalService(clock);
        var adbRunner = new Func<IReadOnlyList<string>, TimeSpan, CancellationToken, Task<AdbCommandResult>>((args, _, _) =>
            Task.FromResult(args.Contains("reverse")
                ? new AdbCommandResult(1, string.Empty, "error: no devices/emulators found")
                : new AdbCommandResult(0, string.Empty, string.Empty)));
        var adb = new AdbDeviceManager(new AdbClient(runner: adbRunner), log);
        var registry = new DeviceRegistryService();
        var service = new DeviceService(pairing, portal, adb, registry, log, clock);

        var offerResult = await service.CreatePairingOfferAsync(new PairingOfferOptions(HostAddresses: ["192.168.1.10"], ProxyPort: 8888), ct: Ct);
        Assert.True(offerResult.IsSuccess);
        var offer = offerResult.Value!;
        Assert.Equal(8888, offer.Endpoints[0].Port);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.DevicePairingActivity);

        var redeemed = await service.RedeemAsync(offer.Token, new DeviceRegistration("Pixel 9", DevicePlatform.Android, "pixel9"), ct: Ct);
        Assert.True(redeemed.IsSuccess);
        var device = redeemed.Value!;
        Assert.Equal("Pixel 9", device.Name);
        Assert.Single(service.GetDevices());
        Assert.True(service.GetDevices()[0].Online);

        var reused = await service.RedeemAsync(offer.Token, new DeviceRegistration("再次兑换", DevicePlatform.Android), ct: Ct);
        Assert.False(reused.IsSuccess);
        Assert.Equal("device.pairing_invalid", reused.Error!.Code);
        Assert.Single(await service.ListPairedAsync(ct: Ct));

        Assert.True((await service.RevokeDeviceAsync(device.Id, ct: Ct)).IsSuccess);
        Assert.Empty(service.GetDevices());
        var revokeMissing = await service.RevokeDeviceAsync(device.Id, ct: Ct);
        Assert.False(revokeMissing.IsSuccess);
        Assert.Equal("device.not_found", revokeMissing.Error!.Code);

        var badPortal = await service.StartPortalAsync(new PortalOptions(Port: 70000), ct: Ct);
        Assert.False(badPortal.IsSuccess);
        Assert.Equal("device.invalid_port", badPortal.Error!.Code);
        var portalInfo = await service.StartPortalAsync(new PortalOptions(Port: 18080, BindLan: false), ct: Ct);
        Assert.True(portalInfo.IsSuccess);
        Assert.Equal(18080, portalInfo.Value!.Port);
        Assert.True(service.StopPortal());
        Assert.False(service.StopPortal());

        var badSerial = await service.SetupAdbProxyAsync(" ", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 8888), ct: Ct);
        Assert.False(badSerial.IsSuccess);
        Assert.Equal("device.invalid_serial", badSerial.Error!.Code);

        var adbResult = await service.SetupAdbProxyAsync("emulator-5554", new AdbProxyOptions(AdbProxyMode.ReverseTcp, "127.0.0.1", 8888), ct: Ct);
        Assert.True(adbResult.IsSuccess);
        Assert.False(adbResult.Value!.Supported);
        Assert.Contains("no devices", adbResult.Value.Reason);

        var restore = await service.RestoreAdbProxyAsync("emulator-5554", ct: Ct);
        Assert.False(restore.IsSuccess);
        Assert.Equal("device.adb_setup_not_found", restore.Error!.Code);
    }

    [Fact]
    public async Task TunnelService_StartsGatewayConnectsPoliciesAndPackets()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 27, 3, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var server = new MobileGatewayServer(clock: clock);
        var service = new TunnelService(server, log, clock);
        var connected = 0;
        var disconnected = 0;
        service.DeviceConnected += _ => connected++;
        service.DeviceDisconnected += _ => disconnected++;

        var bad = await service.StartGatewayAsync(new TunnelServerOptions(Port: 0), ct: Ct);
        Assert.False(bad.IsSuccess);
        Assert.Equal("tunnel.invalid_options", bad.Error!.Code);

        var firstConnection = Guid.NewGuid();
        var notRunning = await service.ConnectDeviceAsync(firstConnection, "phone-1", ct: Ct);
        Assert.False(notRunning.IsSuccess);
        Assert.Equal("tunnel.not_running", notRunning.Error!.Code);

        var started = await service.StartGatewayAsync(new TunnelServerOptions(Port: 9443, MaxDevices: 2), ct: Ct);
        Assert.True(started.IsSuccess);
        Assert.True(started.Value!.Running);
        Assert.Equal(9443, started.Value.Port);
        Assert.NotNull(started.Value.Note);

        var phone1 = await service.ConnectDeviceAsync(firstConnection, "phone-1", ct: Ct);
        Assert.True(phone1.IsSuccess);
        Assert.StartsWith("10.66.", phone1.Value!.AssignedAddress);
        Assert.Equal(1, connected);
        Assert.Single(service.GetConnectedDevices());
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.TunnelDeviceConnected);

        var duplicate = await service.ConnectDeviceAsync(Guid.NewGuid(), "phone-1", ct: Ct);
        Assert.False(duplicate.IsSuccess);
        Assert.Equal("tunnel.duplicate_device", duplicate.Error!.Code);

        var phone2 = await service.ConnectDeviceAsync(Guid.NewGuid(), "phone-2", ct: Ct);
        Assert.True(phone2.IsSuccess);
        var limited = await service.ConnectDeviceAsync(Guid.NewGuid(), "phone-3", ct: Ct);
        Assert.False(limited.IsSuccess);
        Assert.Equal("tunnel.device_limit", limited.Error!.Code);

        var policy = await service.SendPolicyAsync("phone-1", new TunnelPolicyUpdate(InterceptHosts: ["api.example.com"], EnableMitm: false), ct: Ct);
        Assert.True(policy.IsSuccess);
        Assert.Equal(["api.example.com"], policy.Value!.Policy!.InterceptHosts);
        var missingPolicy = await service.SendPolicyAsync("ghost", new TunnelPolicyUpdate(), ct: Ct);
        Assert.False(missingPolicy.IsSuccess);
        Assert.Equal("tunnel.device_not_found", missingPolicy.Error!.Code);

        var ingested = new List<byte[]>();
        server.Gateway.PacketIngested += (_, packet) => ingested.Add(packet.ToArray());
        Assert.True(await service.IngestIpPacketAsync(firstConnection, new byte[] { 0x45, 0x00 }, ct: Ct));
        Assert.Single(ingested);
        Assert.False(service.SendDownlinkPacket(Guid.NewGuid(), new byte[] { 0x45 }));
        Assert.True(service.SendDownlinkPacket(firstConnection, new byte[] { 0x45, 0x01 }));

        await using var enumerator = service.ReadDownlinkPacketsAsync(firstConnection, ct: Ct).GetAsyncEnumerator(Ct);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(new byte[] { 0x45, 0x01 }, enumerator.Current.ToArray());

        var timeout = await service.DisconnectDeviceAsync(firstConnection, heartbeatTimeout: true, ct: Ct);
        Assert.True(timeout.IsSuccess);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.TunnelHeartbeatMissed);
        Assert.Equal(1, disconnected);
        var again = await service.DisconnectDeviceAsync(firstConnection, ct: Ct);
        Assert.False(again.IsSuccess);
        Assert.Equal("tunnel.device_not_found", again.Error!.Code);

        var stopped = await service.StopGatewayAsync(ct: Ct);
        Assert.True(stopped.IsSuccess);
        Assert.Empty(service.GetConnectedDevices());
        Assert.Equal(2, disconnected);
        Assert.False(service.IsRunning);
        Assert.True((await service.StopGatewayAsync(ct: Ct)).IsSuccess);
        Assert.False((await service.ConnectDeviceAsync(Guid.NewGuid(), "late", ct: Ct)).IsSuccess);
    }

    [Fact]
    public async Task RemoteService_StartsServerCreatesSourcesAndEnforcesAuthAndLimits()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 27, 4, 0, 0, TimeSpan.Zero));
        var log = new CollectingLogSink();
        var server = new AgentServer(clock);
        var service = new RemoteService(new RemoteSourceFactory(), server, log, clock);

        var bad = await service.StartAgentServerAsync(new AgentServerOptions(Port: 70000), ct: Ct);
        Assert.False(bad.IsSuccess);
        Assert.Equal("remote.invalid_options", bad.Error!.Code);

        var started = await service.StartAgentServerAsync(new AgentServerOptions(Port: 9443, MaxAgents: 1, RequireToken: true, Token: "secret"), ct: Ct);
        Assert.True(started.IsSuccess);
        Assert.True(started.Value!.Running);
        Assert.Equal(9443, started.Value.Port);
        Assert.Equal(1, started.Value.MaxAgents);

        var agentSource = await service.CreateRemoteSourceAsync(new RemoteSourceRequest(RemoteSourceKind.Agent, "192.168.1.2"), ct: Ct);
        Assert.True(agentSource.IsSuccess);
        Assert.Equal(CaptureSourceKind.RemoteAgent, agentSource.Value!.Kind);
        var remoteError = await Assert.ThrowsAsync<NetLensException>(async () => await agentSource.Value.OpenAsync(new CaptureOpenOptions(), Ct));
        Assert.Equal(ErrorKind.Unsupported, remoteError.Error.Kind);
        Assert.Equal("remote.agent.unavailable", remoteError.Error.Code);

        var ssh = await service.CreateRemoteSourceAsync(new RemoteSourceRequest(RemoteSourceKind.SshTShark, "192.168.1.3", User: "root"), ct: Ct);
        Assert.True(ssh.IsSuccess);
        Assert.Equal(CaptureSourceKind.SshTShark, ssh.Value!.Kind);
        var rpcap = await service.CreateRemoteSourceAsync(new RemoteSourceRequest(RemoteSourceKind.Rpcap, "192.168.1.4", Port: 2010), ct: Ct);
        Assert.True(rpcap.IsSuccess);
        Assert.Equal(CaptureSourceKind.Rpcap, rpcap.Value!.Kind);

        Assert.Equal("remote.invalid_request", (await service.CreateRemoteSourceAsync(new RemoteSourceRequest(RemoteSourceKind.Agent, " "), ct: Ct)).Error!.Code);
        Assert.Equal("remote.invalid_port", (await service.CreateRemoteSourceAsync(new RemoteSourceRequest(RemoteSourceKind.SshTShark, "host", Port: 70000), ct: Ct)).Error!.Code);
        Assert.Equal("remote.invalid_request", (await service.CreateRemoteSourceAsync(new RemoteSourceRequest((RemoteSourceKind)99, "host"), ct: Ct)).Error!.Code);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.RemoteAgentActivity);

        var firstConnection = Guid.NewGuid();
        var denied = await service.AcceptAgentAsync(firstConnection, new AgentHello("agent-1", "1.0.0", ["eth0"], "windows"), token: "wrong", ct: Ct);
        Assert.False(denied.IsSuccess);
        Assert.Equal(ErrorKind.Permission, denied.Error!.Kind);
        Assert.Equal("remote.auth_failed", denied.Error.Code);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.RemoteAuthFailed && entry.Level == LogLevel.Error);
        Assert.Empty(service.GetAgents());

        var accepted = await service.AcceptAgentAsync(firstConnection, new AgentHello("agent-1", "1.0.0", ["eth0"], "windows"), token: "secret", ct: Ct);
        Assert.True(accepted.IsSuccess);
        Assert.Single(service.GetAgents());
        Assert.Equal("1.0.0", accepted.Value!.Version);

        var duplicate = await service.AcceptAgentAsync(Guid.NewGuid(), new AgentHello("agent-1", "1.0.0", ["eth0"], "windows"), token: "secret", ct: Ct);
        Assert.False(duplicate.IsSuccess);
        Assert.Equal("remote.duplicate_agent", duplicate.Error!.Code);

        var overLimit = await service.AcceptAgentAsync(Guid.NewGuid(), new AgentHello("agent-2", "1.0.0", ["eth0"], "linux"), token: "secret", ct: Ct);
        Assert.False(overLimit.IsSuccess);
        Assert.Equal("remote.agent_limit", overLimit.Error!.Code);

        await Assert.ThrowsAsync<NetLensException>(async () =>
        {
            await foreach (var _ in server.ReadPacketsAsync("agent-1", ct: Ct))
            {
                // 未接入传输时不应产出任何包。
            }
        });

        Assert.True(service.DisconnectAgent(firstConnection, out var removed));
        Assert.Equal("agent-1", removed!.AgentId);
        Assert.Contains(log.Entries, entry => entry.EventId == LogEvents.RemoteAgentDisconnected && entry.Level == LogLevel.Warn);
        Assert.False(service.DisconnectAgent(firstConnection, out _));
        Assert.True((await service.StopAgentServerAsync(ct: Ct)).IsSuccess);
        Assert.False(service.IsRunning);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;

        public long TimestampNanos => UtcNow.ToUnixTimeMilliseconds() * 1_000_000;
    }

    private sealed class CollectingLogSink : ILogSink
    {
        public List<LogEntry> Entries { get; } = [];

        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry) => Entries.Add(entry);

        public void Flush()
        {
        }
    }
}
