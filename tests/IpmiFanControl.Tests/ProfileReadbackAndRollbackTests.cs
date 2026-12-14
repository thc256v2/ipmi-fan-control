using IpmiFanControl.Core.Abstractions;
using IpmiFanControl.Core.Models;
using IpmiFanControl.Core.Options;
using IpmiFanControl.Infrastructure.Dell;
using IpmiFanControl.Infrastructure.Ipmi;
using IpmiFanControl.Infrastructure.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IpmiFanControl.Tests;

public class ProfileReadbackAndRollbackTests
{
    [Fact]
    public async Task Simulator_ApplyProfile_ReadbackMatchesRequested()
    {
        var transport = new SimulatorIpmiTransport();
        var server = new ManagedServer
        {
            Id = Guid.NewGuid(),
            Name = "sim-r750-verified",
            BmcHost = "127.0.0.1",
            PreferredTransport = TransportMode.Simulator
        };
        var creds = new BmcCredentials { Username = "sim", Password = "sim" };

        var discovery = await transport.DiscoverAsync(server, creds);
        Assert.True(discovery.Success);
        Assert.True(discovery.Capabilities.Any(c => c.Name == "thermal_profile_write" && c.Supported));

        var profile = DellProfiles.Find("dell-max-perf")!;
        var apply = await transport.ApplyProfileAsync(server, creds, profile);
        Assert.True(apply.Success);
        Assert.Equal(profile.Id, apply.ReadbackProfileId);
        Assert.Equal(profile.Id, await transport.ReadActiveProfileAsync(server, creds));
    }

    [Fact]
    public async Task Simulator_FailedWrite_DoesNotChangeProfile()
    {
        var transport = new SimulatorIpmiTransport();
        var server = new ManagedServer
        {
            Id = Guid.NewGuid(),
            Name = "sim-failwrite",
            BmcHost = "127.0.0.1"
        };
        var creds = new BmcCredentials { Username = "sim", Password = "sim" };
        await transport.DiscoverAsync(server, creds);
        var before = await transport.ReadActiveProfileAsync(server, creds);

        var apply = await transport.ApplyProfileAsync(server, creds, DellProfiles.Find("dell-min-power")!);
        Assert.False(apply.Success);
        Assert.Equal(before, await transport.ReadActiveProfileAsync(server, creds));
    }

    [Fact]
    public void SensorsHealthyForChange_RefusesCriticalInlet()
    {
        var server = new ManagedServer
        {
            InletCritC = 38,
            CpuCritC = 90,
            LastSuccessfulPollUtc = DateTimeOffset.UtcNow,
            StaleAfterSeconds = 120,
            PreferredTransport = TransportMode.Simulator
        };
        var sensors = new[]
        {
            new SensorSnapshot { Name = "Inlet Temp", Kind = SensorKind.Inlet, Value = 40, Health = SensorHealth.Ok },
            new SensorSnapshot { Name = "Temp_CPU1", Kind = SensorKind.Cpu, Value = 50, Health = SensorHealth.Ok }
        };

        var ok = ProfileChangeService.SensorsHealthyForChange(server, sensors, out var reason);
        Assert.False(ok);
        Assert.Contains("inlet", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DellAdapter_RequiresExactModelAndFirmware_NotVendorAlone()
    {
        var options = Options.Create(new AppOptions
        {
            Dell = new DellWriteAdapterOptions
            {
                AllowedModels = ["PowerEdge R750"],
                MinimumFirmware = "3.30.30.30"
            }
        });
        var adapter = new DellIdracRedfishAdapter(options, new FakeHttpClientFactory(), NullLogger<DellIdracRedfishAdapter>.Instance);

        var vendorOnly = new ManagedServer { Vendor = "Dell" };
        Assert.False(adapter.TryMatch(vendorOnly, out var reason1));
        Assert.Contains("Model unknown", reason1);

        var wrongModel = new ManagedServer { Vendor = "Dell", Model = "PowerEdge T40", FirmwareVersion = "7.00.00.00" };
        Assert.False(adapter.TryMatch(wrongModel, out _));

        var oldFw = new ManagedServer { Vendor = "Dell", Model = "PowerEdge R750", FirmwareVersion = "2.10.10.10" };
        Assert.False(adapter.TryMatch(oldFw, out _));

        var ok = new ManagedServer { Vendor = "Dell", Model = "PowerEdge R750", FirmwareVersion = "7.00.00.00" };
        Assert.True(adapter.TryMatch(ok, out var reason));
        Assert.Contains("Exact match", reason);
    }

    [Theory]
    [InlineData("7.00.00.00", "3.30.30.30", true)]
    [InlineData("3.30.30.30", "3.30.30.30", true)]
    [InlineData("3.30.29.00", "3.30.30.30", false)]
    public void FirmwareAtLeast_ComparesDottedVersions(string actual, string minimum, bool expected)
    {
        Assert.Equal(expected, DellIdracRedfishAdapter.FirmwareAtLeast(actual, minimum));
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
